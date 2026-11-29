using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Binary.Bethesda.Config;

/// <summary>
/// Declarative JSON specification for translatable subrecords and context pointer fields.
/// </summary>
public sealed class SubrecordRegistry
{
    #region JSON DTOs

    public sealed record PluginDefaultsDto(
        string PrimaryEncoding,
        string FallbackEncoding,
        int MaxStandardSubrecordBytes,
        int MaxTes4AuthorBytes,
        IReadOnlyList<string> AllowOversizedViaXxxx);

    public sealed record TextSubrecordRule(
        string RecordSig,
        string SubrecordSig,
        string StringTable,
        bool RequireNonNullSpacePad);

    public sealed record ConditionalExtractorRule(
        string RecordSig,
        string SubrecordSig,
        string Condition,
        string StringTable);

    public sealed record ContextPointerRule(
        string RecordSig,
        string SubrecordSig,
        string EdgeKind);

    private sealed record RegistryFileDto(
        string GameId,
        PluginDefaultsDto PluginDefaults,
        IReadOnlyList<TextSubrecordRule> TextSubrecords,
        IReadOnlyList<ConditionalExtractorRule> ConditionalExtractors,
        IReadOnlyList<ContextPointerRule> ContextPointers,
        string? DisplayName = null,
        IReadOnlyList<string>? BaseMasterNames = null,
        IReadOnlyDictionary<string, string>? SemanticDomainMap = null);

    #endregion

    #region Fields & Construction

    private readonly Dictionary<(string Rec, string Sub), TextSubrecordRule> _exactRules = new();
    private readonly Dictionary<string, TextSubrecordRule> _wildcardRules = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Rec, string Sub), ContextPointerRule> _pointerRules = new();
    private readonly Dictionary<string, SemanticDomain> _domainOverrides = new(StringComparer.OrdinalIgnoreCase);

    public string GameId { get; }
    public string DisplayName { get; }
    public IReadOnlyList<string> BaseMasterNames { get; }
    public IReadOnlyDictionary<string, SemanticDomain> SemanticDomainMap => _domainOverrides;
    public PluginDefaultsDto Defaults { get; }
    public IReadOnlyList<ConditionalExtractorRule> ConditionalExtractors { get; }
    public Encoding PrimaryEncoding { get; }
    public Encoding FallbackEncoding { get; }

    private SubrecordRegistry(RegistryFileDto dto)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        GameId = dto.GameId;
        DisplayName = string.IsNullOrWhiteSpace(dto.DisplayName) ? dto.GameId : dto.DisplayName;
        BaseMasterNames = dto.BaseMasterNames ?? ["Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"];
        Defaults = dto.PluginDefaults;
        ConditionalExtractors = dto.ConditionalExtractors;
        PrimaryEncoding = Encoding.GetEncoding(dto.PluginDefaults.PrimaryEncoding, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        FallbackEncoding = Encoding.GetEncoding(dto.PluginDefaults.FallbackEncoding);

        if (dto.SemanticDomainMap is not null)
        {
            foreach ((string key, string val) in dto.SemanticDomainMap)
                _domainOverrides[key] = SemanticDomainMapper.ParseDbValue(val);
        }

        foreach (TextSubrecordRule rule in dto.TextSubrecords)
        {
            if (rule.RecordSig == "*")
                _wildcardRules[rule.SubrecordSig] = rule;
            else
                _exactRules[(rule.RecordSig, rule.SubrecordSig)] = rule;
        }

        foreach (ContextPointerRule ptr in dto.ContextPointers)
            _pointerRules[(ptr.RecordSig, ptr.SubrecordSig)] = ptr;
    }

    /// <summary>Builds a game-agnostic <see cref="GameProfileDescriptor"/> from this registry.</summary>
    public GameProfileDescriptor ToGameProfileDescriptor() => new(
        GameId,
        DisplayName,
        [".esp", ".esm", ".esl"],
        [".bsa"],
        BaseMasterNames,
        Defaults.PrimaryEncoding,
        Defaults.FallbackEncoding,
        _domainOverrides);

    #endregion

    #region Loading & Lookup

    /// <summary>
    /// Loads the registry from a JSON configuration path (defaults to <c>configs/skyrimse.subrecords.json</c>),
    /// preferring external community files on disk and falling back to embedded assembly defaults in single-file mode.
    /// </summary>
    public static SubrecordRegistry LoadFromFile(string? path = null)
    {
        string target = path ?? Path.Combine("configs", "skyrimse.subrecords.json");
        string json = LoadConfigJson(target);
        RegistryFileDto dto = JsonSerializer.Deserialize<RegistryFileDto>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException($"Failed to parse subrecord registry: {target}");

        return new SubrecordRegistry(dto);
    }

    /// <summary>
    /// Resolves whether a subrecord contains translatable text given optional <c>EDID</c> and prior <c>EPFT</c> context.
    /// </summary>
    public bool TryMatchTextSubrecord(
        string recordSig,
        string subrecordSig,
        string edid,
        byte? lastPerkEpft,
        out StringTableKind tableKind,
        out bool requireSpacePad)
    {
        if (_exactRules.TryGetValue((recordSig, subrecordSig), out TextSubrecordRule? exact))
        {
            tableKind = ParseTableKind(exact.StringTable);
            requireSpacePad = exact.RequireNonNullSpacePad;
            return true;
        }

        if (recordSig == "GMST" && subrecordSig == "DATA" && edid.StartsWith('s'))
        {
            tableKind = StringTableKind.Strings;
            requireSpacePad = false;
            return true;
        }

        if (recordSig == "PERK" && subrecordSig == "EPFD" && lastPerkEpft == 7)
        {
            tableKind = StringTableKind.Strings;
            requireSpacePad = false;
            return true;
        }

        if (_wildcardRules.TryGetValue(subrecordSig, out TextSubrecordRule? wild))
        {
            tableKind = ParseTableKind(wild.StringTable);
            requireSpacePad = wild.RequireNonNullSpacePad;
            return true;
        }

        tableKind = StringTableKind.None;
        requireSpacePad = false;
        return false;
    }

    /// <summary>
    /// Looks up a relational FormID pointer edge rule for a given record/subrecord pair.
    /// </summary>
    public bool TryGetContextPointer(string recordSig, string subrecordSig, out ContextEdgeKind edgeKind)
    {
        if (_pointerRules.TryGetValue((recordSig, subrecordSig), out ContextPointerRule? rule) &&
            Enum.TryParse(rule.EdgeKind.Replace("_", string.Empty), ignoreCase: true, out edgeKind))
        {
            return true;
        }

        edgeKind = default;
        return false;
    }

    private static StringTableKind ParseTableKind(string kind) => kind.ToUpperInvariant() switch
    {
        "STRINGS" => StringTableKind.Strings,
        "DLSTRINGS" => StringTableKind.DlStrings,
        "ILSTRINGS" => StringTableKind.IlStrings,
        _ => StringTableKind.None
    };

    /// <summary>
    /// Locates a config file relative to the current directory or application base directory.
    /// </summary>
    public static string ResolveConfigPath(string relativePath)
    {
        if (TryResolveConfigPath(relativePath, out string resolved))
            return resolved;

        throw new FileNotFoundException($"Configuration file not found: {relativePath}");
    }

    /// <summary>
    /// Attempts to resolve a configuration file on disk without throwing.
    /// </summary>
    public static bool TryResolveConfigPath(string relativePath, out string resolved)
    {
        if (Path.IsPathRooted(relativePath) && File.Exists(relativePath))
        {
            resolved = relativePath;
            return true;
        }

        string?[] roots = [AppContext.BaseDirectory, Environment.CurrentDirectory];
        foreach (string? root in roots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            DirectoryInfo? dir = new(root);
            while (dir is not null)
            {
                string candidate = Path.Combine(dir.FullName, relativePath);
                if (File.Exists(candidate))
                {
                    resolved = candidate;
                    return true;
                }
                dir = dir.Parent;
            }
        }

        resolved = string.Empty;
        return false;
    }

    /// <summary>
    /// Reads a JSON configuration from disk if present, falling back to an embedded assembly resource for standalone single-file execution.
    /// </summary>
    public static string LoadConfigJson(string relativePath)
    {
        if (TryResolveConfigPath(relativePath, out string resolved))
            return File.ReadAllText(resolved);

        string normalized = relativePath.Replace('\\', '/').TrimStart('/');
        string fileOnly = $"configs/{Path.GetFileName(normalized)}";
        var asm = typeof(SubrecordRegistry).Assembly;
        using Stream? stream = asm.GetManifestResourceStream(normalized) ?? asm.GetManifestResourceStream(fileOnly);
        if (stream is null)
            throw new FileNotFoundException($"Configuration file not found on disk or in embedded resources: {relativePath}");

        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    #endregion
}
