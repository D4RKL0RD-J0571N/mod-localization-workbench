using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Archives;

/// <summary>
/// Indexed file entry inside a Skyrim LE/SE <c>.BSA</c> archive.
/// </summary>
public sealed record BsaFileEntry(
    string VirtualPath,
    uint RawSizeField,
    uint Offset,
    bool IsCompressed);

/// <summary>
/// Clean-room read-only extractor for Bethesda <c>.BSA</c> v104 (<c>ZLib</c>) and v105 (<c>LZ4</c>) archives.
/// </summary>
public sealed class BsaArchiveReader : IDisposable
{
    #region Fields & Construction

    private readonly FileStream _stream;
    private readonly uint _version;
    private readonly bool _defaultCompressed;
    private readonly bool _embeddedNames;
    private readonly Dictionary<string, BsaFileEntry> _entries;

    public IReadOnlyCollection<string> FilePaths => _entries.Keys;

    private BsaArchiveReader(
        FileStream stream,
        uint version,
        bool defaultCompressed,
        bool embeddedNames,
        Dictionary<string, BsaFileEntry> entries)
    {
        _stream = stream;
        _version = version;
        _defaultCompressed = defaultCompressed;
        _embeddedNames = embeddedNames;
        _entries = entries;
    }

    #endregion

    #region Open & Extract

    /// <summary>
    /// Opens a <c>.BSA</c> archive and indexes all contained file paths.
    /// </summary>
    public static BsaArchiveReader Open(string bsaPath)
    {
        FileStream fs = File.OpenRead(bsaPath);
        byte[] hdr = new byte[36];
        fs.ReadExactly(hdr);

        if (Encoding.ASCII.GetString(hdr, 0, 4) != "BSA\0")
            throw new InvalidDataException($"Not a valid BSA archive: {bsaPath}");

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(4, 4));
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(12, 4));
        uint folderCount = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(16, 4));
        uint fileCount = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(20, 4));
        uint totalFileNameLength = BinaryPrimitives.ReadUInt32LittleEndian(hdr.AsSpan(28, 4));

        bool defaultCompressed = (flags & 0x04) != 0;
        bool embeddedNames = (flags & 0x100) != 0;
        Dictionary<string, BsaFileEntry> entries = ReadDirectory(fs, version, folderCount, fileCount, totalFileNameLength, defaultCompressed);

        return new BsaArchiveReader(fs, version, defaultCompressed, embeddedNames, entries);
    }

    /// <summary>
    /// Extracts a file payload by virtual archive path (e.g. <c>strings\skyrim_english.strings</c>).
    /// </summary>
    public byte[] ReadFileBytes(string virtualPath)
    {
        if (!_entries.TryGetValue(virtualPath.Replace('/', '\\'), out BsaFileEntry? entry))
            throw new FileNotFoundException($"Archive entry not found: {virtualPath}");

        _stream.Position = entry.Offset;
        int rawSize = (int)(entry.RawSizeField & 0x3FFFFFFF);

        if (_embeddedNames)
        {
            int nameLen = _stream.ReadByte();
            _stream.Position += nameLen;
            rawSize -= 1 + nameLen;
        }

        if (!entry.IsCompressed)
        {
            byte[] plain = new byte[rawSize];
            _stream.ReadExactly(plain);
            return plain;
        }

        byte[] sizeBuf = new byte[4];
        _stream.ReadExactly(sizeBuf);
        int uncompressedSize = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(sizeBuf));
        byte[] compressed = new byte[rawSize - 4];
        _stream.ReadExactly(compressed);

        return _version >= 105
            ? Lz4FrameDecoder.DecompressFrame(compressed, uncompressedSize)
            : DecompressZlib(compressed, uncompressedSize);
    }

    public void Dispose() => _stream.Dispose();

    #endregion

    #region Directory Parsing

    private static Dictionary<string, BsaFileEntry> ReadDirectory(
        FileStream fs,
        uint version,
        uint folderCount,
        uint fileCount,
        uint totalFileNameLength,
        bool defaultCompressed)
    {
        int folderRecSize = version >= 105 ? 24 : 16;
        List<uint> fileCountsPerFolder = new((int)folderCount);
        byte[] folderBuf = new byte[folderRecSize];

        for (int i = 0; i < folderCount; i++)
        {
            fs.ReadExactly(folderBuf);
            fileCountsPerFolder.Add(BinaryPrimitives.ReadUInt32LittleEndian(folderBuf.AsSpan(8, 4)));
        }

        List<(string Folder, uint SizeField, uint Offset)> rawRecords = new((int)fileCount);
        foreach (uint count in fileCountsPerFolder)
        {
            int nameLen = fs.ReadByte();
            byte[] folderNameBytes = new byte[nameLen];
            fs.ReadExactly(folderNameBytes);
            string folderName = Encoding.UTF8.GetString(folderNameBytes, 0, Math.Max(0, nameLen - 1));

            for (int f = 0; f < count; f++)
            {
                byte[] rec = new byte[16];
                fs.ReadExactly(rec);
                uint sizeField = BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(8, 4));
                uint offset = BinaryPrimitives.ReadUInt32LittleEndian(rec.AsSpan(12, 4));
                rawRecords.Add((folderName, sizeField, offset));
            }
        }

        byte[] fileNamesBlob = new byte[totalFileNameLength];
        fs.ReadExactly(fileNamesBlob);
        return AssembleEntries(rawRecords, fileNamesBlob, defaultCompressed);
    }

    private static Dictionary<string, BsaFileEntry> AssembleEntries(
        List<(string Folder, uint SizeField, uint Offset)> rawRecords,
        byte[] fileNamesBlob,
        bool defaultCompressed)
    {
        Dictionary<string, BsaFileEntry> dict = new(rawRecords.Count, StringComparer.OrdinalIgnoreCase);
        int nameCursor = 0;

        foreach (var rec in rawRecords)
        {
            int zero = Array.IndexOf(fileNamesBlob, (byte)0, nameCursor);
            int len = zero >= 0 ? zero - nameCursor : fileNamesBlob.Length - nameCursor;
            string fileName = Encoding.UTF8.GetString(fileNamesBlob, nameCursor, len);
            nameCursor += len + 1;

            string fullPath = string.IsNullOrEmpty(rec.Folder) ? fileName : $"{rec.Folder}\\{fileName}";
            bool toggleCompression = (rec.SizeField & 0x40000000) != 0;
            bool isCompressed = defaultCompressed ^ toggleCompression;
            dict[fullPath] = new BsaFileEntry(fullPath, rec.SizeField, rec.Offset, isCompressed);
        }

        return dict;
    }

    private static byte[] DecompressZlib(byte[] compressed, int expectedSize)
    {
        using MemoryStream ms = new(compressed);
        using ZLibStream zlib = new(ms, CompressionMode.Decompress);
        byte[] output = new byte[expectedSize];
        zlib.ReadExactly(output);
        return output;
    }

    #endregion
}
