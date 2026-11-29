using ModTranslator.Domain.Models;

namespace ModTranslator.Domain.Plugins;

/// <summary>
/// Options controlling format extraction (external string tables, game profile, locale hints).
/// </summary>
public sealed record FormatReadOptions(
    string GameId = "skyrimse",
    string SourceLocale = "en",
    string? DataRootPath = null,
    string? ConfigPath = null);

/// <summary>
/// Options controlling non-destructive surgical output writing.
/// </summary>
public sealed record FormatWriteOptions(
    string GameId = "skyrimse",
    string TargetLocale = "es",
    bool PreserveUntouchedBytes = true);

/// <summary>
/// Normalized extraction bundle emitted by any <see cref="IGameFormatPlugin"/>.
/// </summary>
public sealed record FormatExtractionResult(
    string ContainerRelativePath,
    ContainerKind ContainerKind,
    IReadOnlyList<ExtractedTranslationUnit> Units,
    IReadOnlyList<ContextEntity> ContextEntities,
    IReadOnlyList<ContextEdge> ContextEdges,
    IReadOnlyList<string> Masters,
    uint? HeaderFlags = null);

/// <summary>
/// Summary returned after a format plugin writes a surgically patched output copy.
/// </summary>
public sealed record FormatWriteResult(
    string OutputFilePath,
    int WrittenUnitCount,
    int SkippedUnitCount);

/// <summary>
/// Pluggable game/mod format codec supporting extraction and non-destructive surgical output.
/// </summary>
public interface IGameFormatPlugin
{
    string PluginId { get; }
    IReadOnlyList<string> SupportedGameIds { get; }
    IReadOnlyList<string> SupportedExtensions { get; }
    bool SupportsSurgicalWrite { get; }

    /// <summary>Returns <c>true</c> if this plugin handles the given file path or magic header bytes.</summary>
    bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes);

    /// <summary>Extracts translatable units and optional relational context from a source container.</summary>
    Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress = null,
        CancellationToken ct = default);

    /// <summary>Writes a non-destructive patched copy applying translations keyed by <c>StableUnitKey</c>.</summary>
    Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct = default);
}
