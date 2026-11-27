using System.Buffers.Binary;
using System.Text;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Strings;

/// <summary>
/// Holds loaded <c>.STRINGS</c>, <c>.DLSTRINGS</c>, and <c>.ILSTRINGS</c> tables for localized plugins.
/// </summary>
public sealed class StringsLookupSet
{
    public IReadOnlyDictionary<uint, string> Strings { get; init; } = new Dictionary<uint, string>();
    public IReadOnlyDictionary<uint, string> DlStrings { get; init; } = new Dictionary<uint, string>();
    public IReadOnlyDictionary<uint, string> IlStrings { get; init; } = new Dictionary<uint, string>();

    /// <summary>
    /// Resolves a 32-bit string ID from the appropriate table.
    /// </summary>
    public string? Resolve(StringTableKind kind, uint id)
    {
        IReadOnlyDictionary<uint, string> dict = kind switch
        {
            StringTableKind.DlStrings => DlStrings,
            StringTableKind.IlStrings => IlStrings,
            _ => Strings
        };
        return dict.TryGetValue(id, out string? value) ? value : null;
    }
}

/// <summary>
/// Clean-room reader and writer for Bethesda <c>.STRINGS</c>, <c>.DLSTRINGS</c>, and <c>.ILSTRINGS</c> binary files.
/// </summary>
public static class StringsTableCodec
{
    #region Public Read & Write

    /// <summary>
    /// Loads a <c>.STRINGS</c>, <c>.DLSTRINGS</c>, or <c>.ILSTRINGS</c> table from raw bytes.
    /// </summary>
    public static Dictionary<uint, string> ReadBytes(ReadOnlySpan<byte> data, bool lengthPrefixed, Encoding encoding)
    {
        Dictionary<uint, string> map = new();
        if (data.Length < 8)
            return map;

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[..4]);
        int dataStart = checked(8 + (int)count * 8);
        if (dataStart > data.Length)
            throw new InvalidDataException("Corrupt Bethesda string table directory.");

        for (int i = 0; i < count; i++)
        {
            int entryPos = 8 + i * 8;
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(entryPos, 4));
            int relOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(entryPos + 4, 4)));
            int absOffset = dataStart + relOffset;

            if (absOffset >= 0 && absOffset < data.Length)
                map[id] = ReadEntry(data[absOffset..], lengthPrefixed, encoding);
        }

        return map;
    }

    /// <summary>
    /// Serializes a string dictionary into Bethesda <c>.STRINGS</c>/<c>.DLSTRINGS</c>/<c>.ILSTRINGS</c> binary format.
    /// </summary>
    public static byte[] WriteBytes(IReadOnlyDictionary<uint, string> entries, bool lengthPrefixed, Encoding encoding)
    {
        List<KeyValuePair<uint, string>> ordered = entries.OrderBy(kv => kv.Key).ToList();
        using MemoryStream dataBlob = new();
        using MemoryStream dirBlob = new();

        foreach ((uint id, string text) in ordered)
        {
            uint relOffset = checked((uint)dataBlob.Position);
            WriteDirectoryEntry(dirBlob, id, relOffset);
            WriteStringPayload(dataBlob, text, lengthPrefixed, encoding);
        }

        byte[] header = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0, 4), (uint)ordered.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4, 4), (uint)dataBlob.Length);

        using MemoryStream output = new(checked(8 + (int)dirBlob.Length + (int)dataBlob.Length));
        output.Write(header);
        dirBlob.Position = 0;
        dirBlob.CopyTo(output);
        dataBlob.Position = 0;
        dataBlob.CopyTo(output);
        return output.ToArray();
    }

    #endregion

    #region Private Binary Helpers

    private static string ReadEntry(ReadOnlySpan<byte> slice, bool lengthPrefixed, Encoding encoding)
    {
        if (lengthPrefixed)
        {
            if (slice.Length < 4) return string.Empty;
            int len = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(slice[..4]));
            int safeLen = Math.Min(len, slice.Length - 4);
            ReadOnlySpan<byte> payload = slice.Slice(4, safeLen);
            int trim = payload.Length > 0 && payload[^1] == 0 ? payload.Length - 1 : payload.Length;
            return encoding.GetString(payload[..trim]);
        }

        int zero = slice.IndexOf((byte)0);
        ReadOnlySpan<byte> strBytes = zero >= 0 ? slice[..zero] : slice;
        return encoding.GetString(strBytes);
    }

    private static void WriteDirectoryEntry(Stream stream, uint id, uint relOffset)
    {
        byte[] buf = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), id);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), relOffset);
        stream.Write(buf);
    }

    private static void WriteStringPayload(Stream stream, string text, bool lengthPrefixed, Encoding encoding)
    {
        byte[] encoded = encoding.GetBytes(text);
        int totalWithNull = encoded.Length + 1;
        if (lengthPrefixed)
        {
            byte[] lenBuf = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)totalWithNull);
            stream.Write(lenBuf);
        }

        stream.Write(encoded);
        stream.WriteByte(0);
    }

    #endregion
}
