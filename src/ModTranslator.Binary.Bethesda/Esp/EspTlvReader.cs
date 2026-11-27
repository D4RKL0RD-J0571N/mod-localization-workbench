using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Clean-room TLV reader for Skyrim SE/AE <c>ESP</c>/<c>ESM</c>/<c>ESL</c> binary files.
/// </summary>
public static class EspTlvReader
{
    private const int HeaderSize = 24;

    #region Public Read API

    /// <summary>
    /// Reads a plugin file into an <see cref="EspPluginDocument"/> preserving raw bytes for untouched passthrough.
    /// </summary>
    public static EspPluginDocument ReadFile(string filePath)
    {
        byte[] bytes = File.ReadAllBytes(filePath);
        return ReadBytes(bytes, Path.GetFileName(filePath));
    }

    /// <summary>
    /// Reads an <see cref="EspPluginDocument"/> from a byte buffer.
    /// </summary>
    public static EspPluginDocument ReadBytes(byte[] bytes, string fileName)
    {
        if (bytes.Length < HeaderSize)
            throw new InvalidDataException($"File too small to be a Bethesda plugin: {fileName}");

        string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        (EspRecordNode tes4, int nextOffset) = ReadRecordNode(bytes, 0);
        if (tes4.Signature != "TES4")
            throw new InvalidDataException($"Expected TES4 header in {fileName}, found {tes4.Signature}");

        List<string> masters = ParseMasters(tes4.RawPayload);
        EspPluginDocument doc = new()
        {
            FileName = fileName,
            Sha256Hex = sha,
            FileLength = bytes.Length,
            Tes4Header = tes4,
            Masters = masters
        };

        ReadContainerRange(bytes, nextOffset, bytes.Length, doc.TopNodes);
        return doc;
    }

    /// <summary>
    /// Decompresses a record payload when the <c>0x00040000</c> flag is set.
    /// </summary>
    public static ReadOnlyMemory<byte> GetDecompressedPayload(EspRecordNode record)
    {
        if (!record.IsCompressed)
            return record.RawPayload;

        if (record.RawPayload.Length < 4)
            throw new InvalidDataException($"Compressed record {record.Signature} ({record.RawFormId:X8}) truncated.");

        uint expectedLen = BinaryPrimitives.ReadUInt32LittleEndian(record.RawPayload.AsSpan(0, 4));
        using MemoryStream compressedStream = new(record.RawPayload, 4, record.RawPayload.Length - 4, writable: false);
        using ZLibStream zlib = new(compressedStream, CompressionMode.Decompress);
        byte[] output = new byte[expectedLen];
        zlib.ReadExactly(output);
        return output;
    }

    /// <summary>
    /// Enumerates subrecords inside a decompressed record payload, honoring <c>XXXX</c> 32-bit length prefixes.
    /// </summary>
    public static List<EspSubrecordSlice> ParseSubrecords(ReadOnlySpan<byte> payload)
    {
        List<EspSubrecordSlice> list = [];
        int pos = 0;
        int? pendingXxxxLength = null;

        while (pos + 6 <= payload.Length)
        {
            string subSig = Encoding.ASCII.GetString(payload.Slice(pos, 4));
            ushort rawLen = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(pos + 4, 2));
            pos += 6;

            if (subSig == "XXXX" && rawLen == 4 && pos + 4 <= payload.Length)
            {
                pendingXxxxLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos, 4)));
                pos += 4;
                continue;
            }

            int actualLen = pendingXxxxLength ?? rawLen;
            bool hadXxxx = pendingXxxxLength.HasValue;
            pendingXxxxLength = null;

            if (pos + actualLen > payload.Length)
                break;

            byte[] sliceBytes = payload.Slice(pos, actualLen).ToArray();
            list.Add(new EspSubrecordSlice(subSig, pos, actualLen, hadXxxx, sliceBytes));
            pos += actualLen;
        }

        return list;
    }

    #endregion

    #region Private TLV Walkers

    private static void ReadContainerRange(byte[] bytes, int offset, int limit, List<EspTreeNode> target)
    {
        int pos = offset;
        while (pos + HeaderSize <= limit)
        {
            string sig = Encoding.ASCII.GetString(bytes, pos, 4);
            if (sig == "GRUP")
            {
                (EspGroupNode grup, int nextPos) = ReadGroupNode(bytes, pos, limit);
                target.Add(grup);
                pos = nextPos;
            }
            else
            {
                (EspRecordNode rec, int nextPos) = ReadRecordNode(bytes, pos);
                target.Add(rec);
                pos = nextPos;
            }
        }
    }

    private static (EspGroupNode Group, int NextOffset) ReadGroupNode(byte[] bytes, int offset, int limit)
    {
        uint groupSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4, 4));
        if (groupSize < HeaderSize || offset + groupSize > limit)
            throw new InvalidDataException($"Corrupt GRUP size {groupSize} at offset {offset}.");

        EspGroupNode group = new()
        {
            Signature = "GRUP",
            LabelBytes = bytes.AsSpan(offset + 8, 4).ToArray(),
            GroupType = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 12, 4)),
            StampBytes = bytes.AsSpan(offset + 16, 8).ToArray()
        };

        int end = checked(offset + (int)groupSize);
        ReadContainerRange(bytes, offset + HeaderSize, end, group.Children);
        return (group, end);
    }

    private static (EspRecordNode Record, int NextOffset) ReadRecordNode(byte[] bytes, int offset)
    {
        ReadOnlySpan<byte> hdr = bytes.AsSpan(offset, HeaderSize);
        string sig = Encoding.ASCII.GetString(hdr[..4]);
        uint dataSize = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(4, 4));
        int end = checked(offset + HeaderSize + (int)dataSize);

        EspRecordNode rec = new()
        {
            Signature = sig,
            DataSize = dataSize,
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(8, 4)),
            RawFormId = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(12, 4)),
            VersionControlBytes = hdr.Slice(16, 4).ToArray(),
            FormVersion = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(20, 2)),
            UnknownTail = BinaryPrimitives.ReadUInt16LittleEndian(hdr.Slice(22, 2)),
            RawPayload = bytes.AsSpan(offset + HeaderSize, (int)dataSize).ToArray()
        };

        return (rec, end);
    }

    private static List<string> ParseMasters(ReadOnlySpan<byte> tes4Payload)
    {
        List<string> masters = [];
        foreach (EspSubrecordSlice sub in ParseSubrecords(tes4Payload))
        {
            if (sub.Signature == "MAST" && sub.PayloadLength > 0)
            {
                ReadOnlySpan<byte> span = sub.Payload.Span;
                int len = span[^1] == 0 ? span.Length - 1 : span.Length;
                masters.Add(Encoding.UTF8.GetString(span[..len]));
            }
        }

        return masters;
    }

    #endregion
}
