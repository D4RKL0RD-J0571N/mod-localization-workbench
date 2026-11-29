namespace ModTranslator.Domain.Models;

/// <summary>
/// Six-state Human-in-the-Loop editorial workflow state for a translation unit.
/// </summary>
public enum HitlState
{
    Untranslated,
    MtSuggested,
    NeedsReview,
    HumanEdited,
    Approved,
    Locked
}

/// <summary>
/// Four-way upstream source comparison status across mod versions or branches.
/// </summary>
public enum UpstreamDiffStatus
{
    Base,
    Unchanged,
    SourceModified,
    Added,
    Removed
}

/// <summary>
/// Deterministic quality-assurance severity level.
/// </summary>
public enum QaSeverity
{
    Ok,
    Info,
    Warn,
    Error
}

/// <summary>
/// Compiled Papyrus (.PEX) string-table safety classification derived via call-site dataflow.
/// </summary>
public enum PexSafetyTier
{
    Na,
    Tier1UiSafe,
    Tier2ReviewGated,
    Tier3StructuralLocked
}

/// <summary>
/// Origin storage class for a localized string inside a Bethesda plugin or companion file.
/// </summary>
public enum StringTableKind
{
    None,
    Strings,
    DlStrings,
    IlStrings,
    Vmad,
    Pex,
    KeyValue
}

/// <summary>
/// Imported mod asset container type.
/// </summary>
public enum ContainerKind
{
    Esp,
    Esm,
    Esl,
    Strings,
    Pex,
    SkyUiTxt,
    McmJson,
    FomodXml,
    DsdJson,
    GenericJson,
    GenericXml,
    AssetDds,
    AssetPng
}

/// <summary>
/// Actor identity recorded in immutable revision logs and SQLite guard context.
/// </summary>
public enum ActorKind
{
    Human,
    PluginPairHarvest,
    TmPrefill,
    UpstreamDiff,
    AiCandidateAccept,
    QaBatchFix,
    AiGateway
}

/// <summary>
/// Relational entity classification inside the Bethesda context graph.
/// </summary>
public enum ContextEntityKind
{
    Npc,
    Vtyp,
    Race,
    Qust,
    Dial,
    Info,
    Mgef,
    Spel,
    Book,
    PexObject
}

/// <summary>
/// Directed edge relationship inside the Bethesda context graph.
/// </summary>
public enum ContextEdgeKind
{
    Speaker,
    VoiceType,
    Race,
    OwningQuest,
    TopicParent,
    TopicLinkTo,
    SharedInfo,
    MagicEffect,
    QuestAlias
}

/// <summary>
/// Glossary matching rule classification.
/// </summary>
public enum GlossaryTermKind
{
    Preferred,
    DoNotTranslate,
    Forbidden
}

/// <summary>
/// Grid search matching algorithm.
/// </summary>
public enum SearchMode
{
    Smart,
    Substring,
    Exact,
    Regex,
    Fts5
}

/// <summary>
/// Target column group searched by grid queries.
/// </summary>
public enum SearchScope
{
    All,
    Source,
    Target,
    Identity,
    Notes
}

/// <summary>
/// Quick filter for target completion and structural state.
/// </summary>
public enum TargetPresenceFilter
{
    All,
    Empty,
    Translated,
    IdenticalToSource,
    HasPlaceholders,
    HasPendingCandidates
}
