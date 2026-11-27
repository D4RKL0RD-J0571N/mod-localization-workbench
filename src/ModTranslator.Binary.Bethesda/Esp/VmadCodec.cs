using System.Buffers.Binary;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Extracted string property inside a Skyrim SE <c>VMAD</c> subrecord.
/// </summary>
public sealed record VmadStringEntry(
    string ScriptName,
    string PropertyName,
    int ArrayIndex,
    int LengthOffset,
    int TextOffset,
    int ByteLength,
    string Text);

/// <summary>
/// Clean-room reader and surgical patcher for Papyrus <c>VMAD</c> v4/v5 property string fields.
/// </summary>
public static class VmadCodec
{
    #region Public Extraction & Patching

    /// <summary>
    /// Extracts translatable <c>string</c> (<c>type=2</c>) and <c>string[]</c> (<c>type=12</c>) properties from <c>VMAD</c>.
    /// </summary>
    public static List<VmadStringEntry> ExtractStrings(ReadOnlySpan<byte> vmad, Encoding primary, Encoding fallback)
    {
        List<VmadStringEntry> results = [];
        if (vmad.Length < 6)
            return results;

        short version = BinaryPrimitives.ReadInt16LittleEndian(vmad[..2]);
        short objFormat = BinaryPrimitives.ReadInt16LittleEndian(vmad.Slice(2, 2));
        if (version < 4 || version > 6)
            return results;

        int pos = 4;
        if (!TryReadU16(vmad, ref pos, out ushort scriptCount))
            return results;

        for (int s = 0; s < scriptCount; s++)
        {
            if (!TryParseScript(vmad, ref pos, version, primary, fallback, results))
                break;
        }

        _ = objFormat;
        return results;
    }

    /// <summary>
    /// Rewrites matching <c>VMAD</c> property strings while preserving all trailing script/fragment bytes verbatim.
    /// </summary>
    public static byte[] PatchStrings(
        byte[] originalVmad,
        IReadOnlyDictionary<(string Script, string Prop, int Index), string> replacements,
        Encoding targetEncoding)
    {
        List<VmadStringEntry> entries = ExtractStrings(originalVmad, targetEncoding, targetEncoding);
        List<(VmadStringEntry Entry, string NewText)> edits = [];

        foreach (VmadStringEntry entry in entries)
        {
            if (replacements.TryGetValue((entry.ScriptName, entry.PropertyName, entry.ArrayIndex), out string? next))
                edits.Add((entry, next));
        }

        if (edits.Count == 0)
            return originalVmad;

        edits.Sort((a, b) => a.Entry.LengthOffset.CompareTo(b.Entry.LengthOffset));
        return RebuildPatchedBuffer(originalVmad, edits, targetEncoding);
    }

    #endregion

    #region Binary Property Walkers

    private static bool TryParseScript(
        ReadOnlySpan<byte> buf,
        ref int pos,
        short version,
        Encoding primary,
        Encoding fallback,
        List<VmadStringEntry> results)
    {
        if (!TryReadWString(buf, ref pos, primary, fallback, out string scriptName))
            return false;

        if (version >= 4 && !TrySkip(buf, ref pos, 1))
            return false;

        if (!TryReadU16(buf, ref pos, out ushort propCount))
            return false;

        for (int p = 0; p < propCount; p++)
        {
            if (!TryParseProperty(buf, ref pos, version, scriptName, primary, fallback, results))
                return false;
        }

        return true;
    }

    private static bool TryParseProperty(
        ReadOnlySpan<byte> buf,
        ref int pos,
        short version,
        string scriptName,
        Encoding primary,
        Encoding fallback,
        List<VmadStringEntry> results)
    {
        if (!TryReadWString(buf, ref pos, primary, fallback, out string propName))
            return false;
        if (!TryReadU8(buf, ref pos, out byte propType))
            return false;
        if (version >= 4 && !TrySkip(buf, ref pos, 1))
            return false;

        return propType switch
        {
            1 => TrySkip(buf, ref pos, 8),
            2 => CaptureStringValue(buf, ref pos, scriptName, propName, 0, primary, fallback, results),
            3 or 4 => TrySkip(buf, ref pos, 4),
            5 => TrySkip(buf, ref pos, 1),
            11 => TrySkipObjectArray(buf, ref pos),
            12 => CaptureStringArray(buf, ref pos, scriptName, propName, primary, fallback, results),
            13 or 14 => TrySkipFixedArray(buf, ref pos, 4),
            15 => TrySkipFixedArray(buf, ref pos, 1),
            _ => false
        };
    }

    private static bool CaptureStringArray(
        ReadOnlySpan<byte> buf,
        ref int pos,
        string scriptName,
        string propName,
        Encoding primary,
        Encoding fallback,
        List<VmadStringEntry> results)
    {
        if (!TryReadU32(buf, ref pos, out uint count) || count > 4096)
            return false;

        for (int i = 0; i < count; i++)
        {
            if (!CaptureStringValue(buf, ref pos, scriptName, propName, i, primary, fallback, results))
                return false;
        }

        return true;
    }

    private static bool CaptureStringValue(
        ReadOnlySpan<byte> buf,
        ref int pos,
        string scriptName,
        string propName,
        int arrayIndex,
        Encoding primary,
        Encoding fallback,
        List<VmadStringEntry> results)
    {
        int lenOffset = pos;
        if (!TryReadU16(buf, ref pos, out ushort byteLen) || pos + byteLen > buf.Length)
            return false;

        int textOffset = pos;
        string text = DecodeBytes(buf.Slice(pos, byteLen), primary, fallback);
        pos += byteLen;
        results.Add(new VmadStringEntry(scriptName, propName, arrayIndex, lenOffset, textOffset, byteLen, text));
        return true;
    }

    private static bool TrySkipObjectArray(ReadOnlySpan<byte> buf, ref int pos)
    {
        if (!TryReadU32(buf, ref pos, out uint count) || count > 4096)
            return false;

        return TrySkip(buf, ref pos, checked((int)count * 8));
    }

    private static bool TrySkipFixedArray(ReadOnlySpan<byte> buf, ref int pos, int elemSize)
    {
        if (!TryReadU32(buf, ref pos, out uint count) || count > 65535)
            return false;

        return TrySkip(buf, ref pos, checked((int)count * elemSize));
    }

    private static byte[] RebuildPatchedBuffer(
        byte[] original,
        List<(VmadStringEntry Entry, string NewText)> edits,
        Encoding targetEncoding)
    {
        using MemoryStream ms = new(original.Length + 256);
        int cursor = 0;

        foreach ((VmadStringEntry entry, string newText) in edits)
        {
            ms.Write(original, cursor, entry.LengthOffset - cursor);
            byte[] encoded = targetEncoding.GetBytes(newText);
            byte[] lenBuf = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(lenBuf, checked((ushort)encoded.Length));
            ms.Write(lenBuf);
            ms.Write(encoded);
            cursor = entry.TextOffset + entry.ByteLength;
        }

        ms.Write(original, cursor, original.Length - cursor);
        return ms.ToArray();
    }

    private static bool TryReadWString(ReadOnlySpan<byte> buf, ref int pos, Encoding primary, Encoding fallback, out string value)
    {
        value = string.Empty;
        if (!TryReadU16(buf, ref pos, out ushort len) || pos + len > buf.Length)
            return false;

        value = DecodeBytes(buf.Slice(pos, len), primary, fallback);
        pos += len;
        return true;
    }

    private static string DecodeBytes(ReadOnlySpan<byte> span, Encoding primary, Encoding fallback)
    {
        try { return primary.GetString(span); }
        catch (DecoderFallbackException) { return fallback.GetString(span); }
    }

    private static bool TryReadU8(ReadOnlySpan<byte> buf, ref int pos, out byte value)
    {
        if (pos + 1 > buf.Length) { value = 0; return false; }
        value = buf[pos++];
        return true;
    }

    private static bool TryReadU16(ReadOnlySpan<byte> buf, ref int pos, out ushort value)
    {
        if (pos + 2 > buf.Length) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt16LittleEndian(buf.Slice(pos, 2));
        pos += 2;
        return true;
    }

    private static bool TryReadU32(ReadOnlySpan<byte> buf, ref int pos, out uint value)
    {
        if (pos + 4 > buf.Length) { value = 0; return false; }
        value = BinaryPrimitives.ReadUInt32LittleEndian(buf.Slice(pos, 4));
        pos += 4;
        return true;
    }

    private static bool TrySkip(ReadOnlySpan<byte> buf, ref int pos, int count)
    {
        if (count < 0 || pos + count > buf.Length) return false;
        pos += count;
        return true;
    }

    #endregion
}
