using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Pex;

/// <summary>
/// Parsed string-table entry and call-site safety classification inside a compiled <c>.PEX</c> script.
/// </summary>
public sealed record PexStringEntry(
    int Index,
    string Value,
    PexSafetyTier SafetyTier,
    string? CallSiteContext);

/// <summary>
/// Parsed <c>.PEX</c> document retaining raw header and post-string-table bytecode slices for lossless patching.
/// </summary>
public sealed class PexDocument
{
    public string FileName { get; init; } = string.Empty;
    public string Sha256Hex { get; init; } = string.Empty;
    public bool IsBigEndian { get; init; }
    public ushort GameId { get; init; }
    public string SourceScriptName { get; init; } = string.Empty;
    public int StringTableOffset { get; init; }
    public int PostStringTableOffset { get; init; }
    public byte[] RawBytes { get; init; } = [];
    public IReadOnlyList<string> RawStringTable { get; init; } = [];
    public IReadOnlyList<PexStringEntry> AnalyzedStrings { get; init; } = [];
}

/// <summary>
/// Internal decoded Papyrus operand (<c>ident=0..5</c>).
/// </summary>
internal readonly record struct PexOperand(byte Kind, ushort StringIndex);

/// <summary>
/// Internal decoded Papyrus instruction within a function body.
/// </summary>
internal sealed record PexInstruction(byte OpCode, IReadOnlyList<PexOperand> Operands);

/// <summary>
/// Internal decoded Papyrus function body.
/// </summary>
internal sealed record PexFunctionInfo(
    string ObjectName,
    string StateName,
    string FunctionName,
    IReadOnlyList<PexInstruction> Instructions);
