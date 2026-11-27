namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Base node inside an <c>ESP</c>/<c>ESM</c>/<c>ESL</c> TLV container tree.
/// </summary>
public abstract class EspTreeNode
{
    public string Signature { get; init; } = string.Empty;
}

/// <summary>
/// Hierarchical <c>GRUP</c> container holding child groups and records.
/// </summary>
public sealed class EspGroupNode : EspTreeNode
{
    public byte[] LabelBytes { get; init; } = [];
    public int GroupType { get; init; }
    public byte[] StampBytes { get; init; } = [];
    public List<EspTreeNode> Children { get; } = [];

    /// <summary>
    /// Decodes <see cref="LabelBytes"/> as a 4-byte ASCII FourCC when <see cref="GroupType"/> is 0.
    /// </summary>
    public string LabelAsFourCc() =>
        LabelBytes.Length == 4 ? System.Text.Encoding.ASCII.GetString(LabelBytes) : string.Empty;

    /// <summary>
    /// Decodes <see cref="LabelBytes"/> as a little-endian 32-bit parent FormID.
    /// </summary>
    public uint LabelAsFormId() =>
        LabelBytes.Length == 4 ? BitConverter.ToUInt32(LabelBytes, 0) : 0;
}

/// <summary>
/// Single Bethesda plugin record preserving its exact 24-byte header fields and raw byte payload.
/// </summary>
public sealed class EspRecordNode : EspTreeNode
{
    public uint DataSize { get; init; }
    public uint Flags { get; init; }
    public uint RawFormId { get; init; }
    public byte[] VersionControlBytes { get; init; } = [];
    public ushort FormVersion { get; init; }
    public ushort UnknownTail { get; init; }
    public byte[] RawPayload { get; init; } = [];

    public bool IsEsm => (Flags & 0x00000001) != 0;
    public bool IsLocalized => (Flags & 0x00000080) != 0;
    public bool IsEsl => (Flags & 0x00000200) != 0;
    public bool IsCompressed => (Flags & 0x00040000) != 0;
}

/// <summary>
/// Parsed plugin document retaining raw record payloads for zero-edit byte-identical passthrough.
/// </summary>
public sealed class EspPluginDocument
{
    public string FileName { get; init; } = string.Empty;
    public string Sha256Hex { get; init; } = string.Empty;
    public long FileLength { get; init; }
    public EspRecordNode Tes4Header { get; init; } = new();
    public IReadOnlyList<string> Masters { get; init; } = [];
    public List<EspTreeNode> TopNodes { get; } = [];
}

/// <summary>
/// Decoded subrecord slice inside an uncompressed record payload.
/// </summary>
public sealed record EspSubrecordSlice(
    string Signature,
    int PayloadOffset,
    int PayloadLength,
    bool HasPrecedingXxxx,
    ReadOnlyMemory<byte> Payload);
