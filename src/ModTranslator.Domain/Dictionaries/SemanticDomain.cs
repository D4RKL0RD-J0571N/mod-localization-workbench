namespace ModTranslator.Domain.Dictionaries;

/// <summary>
/// Six canonical localization domains used by <c>.locdict</c> dictionaries to disambiguate identical source text by record role.
/// </summary>
public enum SemanticDomain
{
    General = 0,
    Items = 1,
    NamesActors = 2,
    Places = 3,
    MagicPerks = 4,
    DialogueQuests = 5,
    UiScripts = 6
}

/// <summary>
/// Deterministic mapping between Bethesda <c>(RecordSig, SubrecordSig)</c> signatures and <see cref="SemanticDomain"/>.
/// </summary>
public static class SemanticDomainMapper
{
    #region Lookup Tables

    private static readonly Dictionary<string, SemanticDomain> ExactSubrecordMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BOOK:FULL"] = SemanticDomain.Items,
        ["BOOK:DESC"] = SemanticDomain.DialogueQuests,
        ["BOOK:CNAM"] = SemanticDomain.DialogueQuests,
        ["REFR:FULL"] = SemanticDomain.Places,
        ["CONT:FULL"] = SemanticDomain.Items,
        ["FURN:FULL"] = SemanticDomain.Items
    };

    private static readonly Dictionary<string, SemanticDomain> RecordMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WEAP"] = SemanticDomain.Items,
        ["ARMO"] = SemanticDomain.Items,
        ["ALCH"] = SemanticDomain.Items,
        ["INGR"] = SemanticDomain.Items,
        ["MISC"] = SemanticDomain.Items,
        ["AMMO"] = SemanticDomain.Items,
        ["KEYM"] = SemanticDomain.Items,
        ["SLGM"] = SemanticDomain.Items,
        ["LIGH"] = SemanticDomain.Items,
        ["SCRL"] = SemanticDomain.Items,
        ["CONT"] = SemanticDomain.Items,
        ["FURN"] = SemanticDomain.Items,
        ["FLOR"] = SemanticDomain.Items,
        ["TREE"] = SemanticDomain.Items,

        ["NPC_"] = SemanticDomain.NamesActors,
        ["CREA"] = SemanticDomain.NamesActors,
        ["RACE"] = SemanticDomain.NamesActors,
        ["FACT"] = SemanticDomain.NamesActors,
        ["CLAS"] = SemanticDomain.NamesActors,
        ["CLFM"] = SemanticDomain.NamesActors,

        ["CELL"] = SemanticDomain.Places,
        ["WRLD"] = SemanticDomain.Places,
        ["LCTN"] = SemanticDomain.Places,
        ["REGN"] = SemanticDomain.Places,
        ["REFR"] = SemanticDomain.Places,

        ["SPEL"] = SemanticDomain.MagicPerks,
        ["MGEF"] = SemanticDomain.MagicPerks,
        ["ENCH"] = SemanticDomain.MagicPerks,
        ["PERK"] = SemanticDomain.MagicPerks,
        ["SHOU"] = SemanticDomain.MagicPerks,
        ["WOOP"] = SemanticDomain.MagicPerks,
        ["AVIF"] = SemanticDomain.MagicPerks,

        ["QUST"] = SemanticDomain.DialogueQuests,
        ["DIAL"] = SemanticDomain.DialogueQuests,
        ["INFO"] = SemanticDomain.DialogueQuests,
        ["BOOK"] = SemanticDomain.DialogueQuests,
        ["NOTE"] = SemanticDomain.DialogueQuests,
        ["LSCR"] = SemanticDomain.DialogueQuests,

        ["GMST"] = SemanticDomain.UiScripts,
        ["MESG"] = SemanticDomain.UiScripts,
        ["ACTI"] = SemanticDomain.UiScripts,
        ["DOOR"] = SemanticDomain.UiScripts,
        ["BPTD"] = SemanticDomain.UiScripts,
        ["PEX_"] = SemanticDomain.UiScripts,
        ["SKYUI"] = SemanticDomain.UiScripts,
        ["MCM_"] = SemanticDomain.UiScripts,
        ["FOMOD"] = SemanticDomain.UiScripts
    };

    #endregion

    #region Public Mapping & DB Serialization

    /// <summary>Maps a record/subrecord pair (with optional profile overrides) to its canonical <see cref="SemanticDomain"/>.</summary>
    public static SemanticDomain Classify(
        string recordSig,
        string subrecordSig,
        IReadOnlyDictionary<string, SemanticDomain>? overrides = null)
    {
        string composite = $"{recordSig}:{subrecordSig}";
        if (overrides is not null)
        {
            if (overrides.TryGetValue(composite, out SemanticDomain exactOverride))
                return exactOverride;
            if (overrides.TryGetValue(recordSig, out SemanticDomain recOverride))
                return recOverride;
        }

        if (ExactSubrecordMap.TryGetValue(composite, out SemanticDomain exact))
            return exact;

        return RecordMap.TryGetValue(recordSig, out SemanticDomain rec)
            ? rec
            : SemanticDomain.General;
    }

    /// <summary>Converts a <see cref="SemanticDomain"/> into its canonical SQLite column token.</summary>
    public static string ToDbValue(SemanticDomain domain) => domain switch
    {
        SemanticDomain.Items => "ITEMS",
        SemanticDomain.NamesActors => "NAMES_ACTORS",
        SemanticDomain.Places => "PLACES",
        SemanticDomain.MagicPerks => "MAGIC_PERKS",
        SemanticDomain.DialogueQuests => "DIALOGUE_QUESTS",
        SemanticDomain.UiScripts => "UI_SCRIPTS",
        _ => "GENERAL"
    };

    /// <summary>Parses a SQLite domain string back into a <see cref="SemanticDomain"/>.</summary>
    public static SemanticDomain ParseDbValue(string? value) => (value ?? string.Empty).ToUpperInvariant() switch
    {
        "ITEMS" => SemanticDomain.Items,
        "NAMES_ACTORS" => SemanticDomain.NamesActors,
        "PLACES" => SemanticDomain.Places,
        "MAGIC_PERKS" => SemanticDomain.MagicPerks,
        "DIALOGUE_QUESTS" => SemanticDomain.DialogueQuests,
        "UI_SCRIPTS" => SemanticDomain.UiScripts,
        _ => SemanticDomain.General
    };

    #endregion
}
