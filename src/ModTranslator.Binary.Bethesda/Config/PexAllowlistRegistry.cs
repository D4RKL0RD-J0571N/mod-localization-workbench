using System.Text.Json;

namespace ModTranslator.Binary.Bethesda.Config;

/// <summary>
/// Declarative JSON rules governing parameter-aware 3-tier safety classification in compiled Papyrus (.PEX) files.
/// </summary>
public sealed class PexAllowlistRegistry
{
    #region JSON DTOs

    public sealed record Tier1CallRule(
        string MethodName,
        IReadOnlyList<int> UiArgs,
        IReadOnlyList<int> LockedArgs);

    private sealed record AllowlistFileDto(
        string GameId,
        int MaxUtf8Bytes,
        IReadOnlyList<Tier1CallRule> Tier1Calls,
        IReadOnlyList<string> Tier1ArrayTargets,
        IReadOnlyList<string> Tier3StructuralCalls);

    #endregion

    #region Fields & Construction

    private readonly Dictionary<string, Tier1CallRule> _tier1Calls;
    private readonly HashSet<string> _tier1ArrayTargets;
    private readonly HashSet<string> _tier3Calls;

    public int MaxUtf8Bytes { get; }

    private PexAllowlistRegistry(AllowlistFileDto dto)
    {
        MaxUtf8Bytes = dto.MaxUtf8Bytes;
        _tier1Calls = dto.Tier1Calls.ToDictionary(c => c.MethodName, StringComparer.OrdinalIgnoreCase);
        _tier1ArrayTargets = new HashSet<string>(dto.Tier1ArrayTargets, StringComparer.OrdinalIgnoreCase);
        _tier3Calls = new HashSet<string>(dto.Tier3StructuralCalls, StringComparer.OrdinalIgnoreCase);
    }

    #endregion

    #region Loading & Queries

    /// <summary>
    /// Loads the PEX allowlist from JSON (defaults to <c>configs/skyrimse.pex-allowlist.json</c>),
    /// falling back to embedded defaults when run from a standalone executable.
    /// </summary>
    public static PexAllowlistRegistry LoadFromFile(string? path = null)
    {
        string target = path ?? Path.Combine("configs", "skyrimse.pex-allowlist.json");
        string json = SubrecordRegistry.LoadConfigJson(target);
        AllowlistFileDto dto = JsonSerializer.Deserialize<AllowlistFileDto>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException($"Failed to parse PEX allowlist: {target}");

        return new PexAllowlistRegistry(dto);
    }

    /// <summary>
    /// Attempts to resolve an allowlisted UI call rule by Papyrus method name.
    /// </summary>
    public bool TryGetTier1Call(string methodName, out Tier1CallRule rule) =>
        _tier1Calls.TryGetValue(methodName, out rule!);

    /// <summary>
    /// Returns true if an array variable target (such as SkyUI <c>Pages</c>) holds UI labels.
    /// </summary>
    public bool IsTier1ArrayTarget(string variableName) =>
        _tier1ArrayTargets.Contains(variableName);

    /// <summary>
    /// Returns true if the Papyrus method strictly consumes structural identifiers/paths.
    /// </summary>
    public bool IsTier3StructuralCall(string methodName) =>
        _tier3Calls.Contains(methodName);

    #endregion
}
