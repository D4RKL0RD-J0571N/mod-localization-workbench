namespace ModTranslator.Domain.Dictionaries;

/// <summary>Trust tier governing stack resolution tie-breaking across community and personal dictionaries.</summary>
public enum DictionaryTierKind
{
    Personal = 0,
    Community = 1,
    OfficialBase = 2,
    WorkspaceHistory = 3
}

/// <summary>Provenance category recorded in <c>dict_sources</c> for each harvested dataset.</summary>
public enum DictionarySourceKind
{
    BaseGameBsa = 0,
    PluginPair = 1,
    LocProjApproved = 2,
    JsonImport = 3,
    TsvImport = 4,
    TmxImport = 5
}

/// <summary>Metadata descriptor stored inside <c>dict_meta</c> of a portable <c>.locdict</c> SQLite database.</summary>
public sealed record DictionaryMetadataDto(
    string DictId,
    string DisplayName,
    string GameId,
    string SourceLocale,
    string TargetLocale,
    DictionaryTierKind TierKind,
    string Version,
    string Author,
    string Description,
    int EntryCount,
    int TermStatCount,
    string FilePath,
    string UpdatedAtUtc);

/// <summary>Input record representing one harvested source-to-target alignment written into a <c>.locdict</c>.</summary>
public sealed record DictionaryEntryInput(
    string FormKey,
    string RecordSig,
    string SubrecordSig,
    SemanticDomain Domain,
    string SourceText,
    string TargetText,
    double QualityWeight = 1.0);

/// <summary>User-configured stack entry pointing to an enabled <c>.locdict</c> file with priority order.</summary>
public sealed record ActiveDictionaryRef(
    string DictId,
    string FilePath,
    bool Enabled,
    int Priority,
    DictionaryTierKind TierKind = DictionaryTierKind.Community);

/// <summary>Configurable rigor ("temperature") controls governing automatic cascade pre-fill behavior.</summary>
public sealed record DictionaryRigorConfig(
    string Preset = "balanced",
    int MinAutoFillConfidence = 80,
    bool AllowN4AutoFill = true,
    bool InjectN5IntoLlm = true)
{
    public static DictionaryRigorConfig Conservative { get; } = new("conservative", 95, AllowN4AutoFill: false, InjectN5IntoLlm: true);
    public static DictionaryRigorConfig Balanced { get; } = new("balanced", 80, AllowN4AutoFill: true, InjectN5IntoLlm: true);
    public static DictionaryRigorConfig Exploratory { get; } = new("exploratory", 50, AllowN4AutoFill: true, InjectN5IntoLlm: true);
}

/// <summary>JSON-serializable portability envelope for community dictionary sharing (<c>.locdict.json</c>).</summary>
public sealed record PortableDictionaryDocument(
    string DictId,
    string DisplayName,
    string GameId,
    string SourceLocale,
    string TargetLocale,
    string TierKind,
    string Version,
    string Author,
    string Description,
    IReadOnlyList<PortableDictionaryEntry> Entries);

/// <summary>Compact JSON entry inside a <see cref="PortableDictionaryDocument"/>.</summary>
public sealed record PortableDictionaryEntry(
    string FormKey,
    string RecordSig,
    string SubrecordSig,
    string SemanticDomain,
    string SourceText,
    string TargetText,
    double QualityWeight = 1.0);
