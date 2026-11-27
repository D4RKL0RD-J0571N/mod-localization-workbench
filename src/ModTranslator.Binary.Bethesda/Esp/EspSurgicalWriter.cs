using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Surgical byte-preserving TLV plugin writer. Untouched records are copied bit-for-bit verbatim,
/// guaranteeing zero-edit round-trips yield identical SHA-256 hashes.
/// </summary>
public static class EspSurgicalWriter
{
    #region Public Write API

    /// <summary>
    /// Writes <paramref name="doc"/> to <paramref name="outputPath"/> applying only matching translations.
    /// </summary>
    public static void WriteFile(
        EspPluginDocument doc,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        string outputPath)
    {
        byte[] output = BuildPluginBytes(doc, registry, translationsByStableKey);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllBytes(outputPath, output);
    }

    /// <summary>
    /// Builds the complete output plugin byte array in memory.
    /// </summary>
    public static byte[] BuildPluginBytes(
        EspPluginDocument doc,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translationsByStableKey)
    {
        using MemoryStream ms = new(checked((int)doc.FileLength + 4096));
        WriteTes4Header(ms, doc, registry, translationsByStableKey);

        foreach (EspTreeNode node in doc.TopNodes)
            WriteNode(ms, node, doc, registry, translationsByStableKey);

        return ms.ToArray();
    }

    #endregion

    #region Node & Record Serialization

    private static void WriteTes4Header(
        Stream stream,
        EspPluginDocument doc,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translations)
    {
        string tes4Key = $"{doc.FileName}:000000";
        WriteRecord(stream, doc.Tes4Header, tes4Key, registry, translations);
    }

    private static void WriteNode(
        Stream stream,
        EspTreeNode node,
        EspPluginDocument doc,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translations)
    {
        if (node is EspGroupNode group)
        {
            WriteGroup(stream, group, doc, registry, translations);
        }
        else if (node is EspRecordNode rec)
        {
            string fk = FormKey.FromRawFormId(rec.RawFormId, doc.Masters, doc.FileName).ToString();
            WriteRecord(stream, rec, fk, registry, translations);
        }
    }

    private static void WriteGroup(
        Stream stream,
        EspGroupNode group,
        EspPluginDocument doc,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translations)
    {
        long startPos = stream.Position;
        byte[] header = new byte[24];
        Encoding.ASCII.GetBytes("GRUP", header.AsSpan(0, 4));
        group.LabelBytes.CopyTo(header, 8);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12, 4), group.GroupType);
        group.StampBytes.CopyTo(header, 16);
        stream.Write(header);

        foreach (EspTreeNode child in group.Children)
            WriteNode(stream, child, doc, registry, translations);

        long endPos = stream.Position;
        uint totalSize = checked((uint)(endPos - startPos));
        stream.Position = startPos + 4;
        byte[] sizeBuf = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(sizeBuf, totalSize);
        stream.Write(sizeBuf);
        stream.Position = endPos;
    }

    private static void WriteRecord(
        Stream stream,
        EspRecordNode rec,
        string formKey,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translations)
    {
        if (rec.IsLocalized || !HasAnyCandidateEdits(rec.Signature, formKey, translations))
        {
            WriteRecordHeader(stream, rec, rec.DataSize);
            stream.Write(rec.RawPayload);
            return;
        }

        byte[] decompressed = EspTlvReader.GetDecompressedPayload(rec).ToArray();
        (byte[] rebuiltPayload, bool changed) = PatchRecordSubrecords(rec.Signature, formKey, decompressed, registry, translations);

        if (!changed)
        {
            WriteRecordHeader(stream, rec, rec.DataSize);
            stream.Write(rec.RawPayload);
            return;
        }

        byte[] finalPayload = rec.IsCompressed ? CompressPayload(rebuiltPayload) : rebuiltPayload;
        WriteRecordHeader(stream, rec, checked((uint)finalPayload.Length));
        stream.Write(finalPayload);
    }

    private static (byte[] Payload, bool Changed) PatchRecordSubrecords(
        string recSig,
        string formKey,
        byte[] decompressed,
        SubrecordRegistry registry,
        IReadOnlyDictionary<string, string> translations)
    {
        List<EspSubrecordSlice> subs = EspTlvReader.ParseSubrecords(decompressed);
        string edid = ExtractEdid(subs, registry);
        byte? lastEpft = null;
        bool changed = false;
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        using MemoryStream ms = new(decompressed.Length + 256);

        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.Signature == "EPFT" && sub.PayloadLength >= 1)
                lastEpft = sub.Payload.Span[0];

            if (sub.Signature == "VMAD")
            {
                byte[] patchedVmad = PatchVmadIfNeeded(formKey, sub.Payload.ToArray(), translations, registry.PrimaryEncoding, ref changed);
                WriteSubrecordBytes(ms, "VMAD", patchedVmad);
                continue;
            }

            if (registry.TryMatchTextSubrecord(recSig, sub.Signature, edid, lastEpft, out _, out bool requireSpacePad) ||
                (recSig == "TES4" && sub.Signature is "CNAM" or "SNAM"))
            {
                int idx = counts.GetValueOrDefault(sub.Signature);
                counts[sub.Signature] = idx + 1;
                string key = $"{formKey}|{recSig}|{sub.Signature}|{idx}";

                if (translations.TryGetValue(key, out string? replacement))
                {
                    string safeText = requireSpacePad && replacement.Length == 0 ? " " : replacement;
                    byte[] encoded = EncodeNullTerminated(safeText, registry.PrimaryEncoding);
                    WriteSubrecordBytes(ms, sub.Signature, encoded);
                    changed = true;
                    continue;
                }
            }

            WriteSubrecordBytes(ms, sub.Signature, sub.Payload.Span);
        }

        return changed ? (ms.ToArray(), true) : (decompressed, false);
    }

    #endregion

    #region Low-Level Subrecord & Compression Helpers

    private static bool HasAnyCandidateEdits(string recSig, string formKey, IReadOnlyDictionary<string, string> translations)
    {
        if (translations.Count == 0)
            return false;

        string prefix = $"{formKey}|{recSig}|";
        string vmadPrefix = $"{formKey}|VMAD|";
        foreach (string key in translations.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal) || key.StartsWith(vmadPrefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static byte[] PatchVmadIfNeeded(
        string formKey,
        byte[] vmadBytes,
        IReadOnlyDictionary<string, string> translations,
        Encoding targetEncoding,
        ref bool changed)
    {
        Dictionary<(string, string, int), string> vmadEdits = new();
        string prefix = $"{formKey}|VMAD|";

        foreach ((string key, string val) in translations)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            string[] parts = key.Split('|');
            if (parts.Length == 4 && int.TryParse(parts[3], out int idx))
            {
                int dot = parts[2].IndexOf('.');
                if (dot > 0)
                    vmadEdits[(parts[2][..dot], parts[2][(dot + 1)..], idx)] = val;
            }
        }

        if (vmadEdits.Count == 0)
            return vmadBytes;

        byte[] result = VmadCodec.PatchStrings(vmadBytes, vmadEdits, targetEncoding);
        if (!ReferenceEquals(result, vmadBytes))
            changed = true;
        return result;
    }

    private static void WriteRecordHeader(Stream stream, EspRecordNode rec, uint dataSize)
    {
        byte[] hdr = new byte[24];
        Encoding.ASCII.GetBytes(rec.Signature, hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(4, 4), dataSize);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(8, 4), rec.Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(12, 4), rec.RawFormId);
        rec.VersionControlBytes.CopyTo(hdr, 16);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(20, 2), rec.FormVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(22, 2), rec.UnknownTail);
        stream.Write(hdr);
    }

    private static void WriteSubrecordBytes(Stream stream, string sig, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > ushort.MaxValue)
        {
            byte[] xxxx = new byte[10];
            Encoding.ASCII.GetBytes("XXXX", xxxx.AsSpan(0, 4));
            BinaryPrimitives.WriteUInt16LittleEndian(xxxx.AsSpan(4, 2), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(xxxx.AsSpan(6, 4), (uint)payload.Length);
            stream.Write(xxxx);
        }

        byte[] subHdr = new byte[6];
        Encoding.ASCII.GetBytes(sig, subHdr.AsSpan(0, 4));
        ushort lenField = payload.Length > ushort.MaxValue ? (ushort)0 : (ushort)payload.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(subHdr.AsSpan(4, 2), lenField);
        stream.Write(subHdr);
        stream.Write(payload);
    }

    private static byte[] CompressPayload(byte[] decompressed)
    {
        using MemoryStream ms = new();
        byte[] lenPrefix = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(lenPrefix, (uint)decompressed.Length);
        ms.Write(lenPrefix);
        using (ZLibStream zlib = new(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(decompressed);
        }

        return ms.ToArray();
    }

    private static byte[] EncodeNullTerminated(string text, Encoding encoding)
    {
        int byteCount = encoding.GetByteCount(text);
        byte[] buf = new byte[byteCount + 1];
        encoding.GetBytes(text, buf);
        buf[byteCount] = 0;
        return buf;
    }

    private static string ExtractEdid(List<EspSubrecordSlice> subs, SubrecordRegistry registry)
    {
        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.Signature == "EDID")
            {
                ReadOnlySpan<byte> span = sub.Payload.Span;
                int zero = span.IndexOf((byte)0);
                return registry.PrimaryEncoding.GetString(zero >= 0 ? span[..zero] : span);
            }
        }

        return string.Empty;
    }

    #endregion
}
