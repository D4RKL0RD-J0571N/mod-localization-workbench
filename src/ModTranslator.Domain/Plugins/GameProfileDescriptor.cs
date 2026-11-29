using ModTranslator.Domain.Dictionaries;

namespace ModTranslator.Domain.Plugins;

/// <summary>
/// Declarative game profile descriptor loaded from <c>configs/&lt;gameId&gt;.subrecords.json</c>
/// (or future <c>configs/&lt;gameId&gt;.profile.json</c>), decoupling game-specific rules from core storage.
/// </summary>
public sealed record GameProfileDescriptor(
    string GameId,
    string DisplayName,
    IReadOnlyList<string> PluginExtensions,
    IReadOnlyList<string> ArchiveExtensions,
    IReadOnlyList<string> BaseMasterNames,
    string DefaultPrimaryEncoding,
    string DefaultFallbackEncoding,
    IReadOnlyDictionary<string, SemanticDomain> RecordDomainMap);

/// <summary>
/// Incremental progress snapshot emitted by format plugins and harvesters during streaming ingestion.
/// </summary>
public sealed record IngestionProgress(
    string Phase,
    int Current,
    int Total,
    string Message);
