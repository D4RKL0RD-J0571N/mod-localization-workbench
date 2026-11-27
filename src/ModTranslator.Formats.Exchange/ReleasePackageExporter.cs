using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Domain.Models;

namespace ModTranslator.Formats.Exchange;

/// <summary>
/// Parameters for building a multi-branch DSD-First Hybrid FOMOD or standalone release package.
/// </summary>
public sealed record BranchBuildInput(
    string BranchSlug,
    string FolderName,
    string DisplayName,
    string Description,
    bool IsRecommended,
    string PluginFileName,
    string TargetLocale,
    IReadOnlyList<TranslationUnitRowDto> Units,
    string? SourcePexPath = null);

/// <summary>
/// Result summary returned after building a release package.
/// </summary>
public sealed record ReleaseBuildSummary(
    string OutputDir,
    int TotalDsdEntries,
    int PatchedPexFiles,
    bool WroteFomod);

/// <summary>
/// Orchestrates exporting DSD JSON files, SHA-256-guarded <c>.PEX</c> patches, and FOMOD manifests.
/// </summary>
public static class ReleasePackageExporter
{
    #region Build Package

    /// <summary>
    /// Builds a complete DSD-First Hybrid FOMOD directory tree for one or more branches.
    /// </summary>
    public static ReleaseBuildSummary BuildDsdFomodPackage(
        string outputRootDir,
        string modName,
        string author,
        string version,
        string website,
        string description,
        string requiredPlugin,
        IReadOnlyList<BranchBuildInput> branches,
        PexAllowlistRegistry pexAllowlist,
        string? optionalAssetsFolderName = null)
    {
        Directory.CreateDirectory(outputRootDir);
        int totalDsd = 0;
        int patchedPex = 0;
        List<FomodBranchOption> fomodOptions = [];

        foreach (BranchBuildInput branch in branches)
        {
            string branchDir = Path.Combine(outputRootDir, branch.FolderName);
            totalDsd += DsdJsonExporter.ExportPluginUnits(branch.PluginFileName, branch.TargetLocale, branch.Units, branchDir);

            if (!string.IsNullOrWhiteSpace(branch.SourcePexPath) && File.Exists(branch.SourcePexPath))
                patchedPex += TryExportPatchedPex(branch, branchDir, pexAllowlist);

            fomodOptions.Add(new FomodBranchOption(branch.DisplayName, branch.Description, branch.FolderName, branch.IsRecommended));
        }

        FomodManifestBuilder.WriteManifests(
            outputRootDir, modName, author, version, website, description, requiredPlugin, fomodOptions, optionalAssetsFolderName);

        return new ReleaseBuildSummary(outputRootDir, totalDsd, patchedPex, WroteFomod: true);
    }

    private static int TryExportPatchedPex(BranchBuildInput branch, string branchDir, PexAllowlistRegistry allowlist)
    {
        Dictionary<int, string> pexEdits = branch.Units
            .Where(u => u.StringTableKind == StringTableKind.Pex &&
                        u.PexSafetyTier != PexSafetyTier.Tier3StructuralLocked &&
                        !string.IsNullOrWhiteSpace(u.TargetText) &&
                        u.TargetText != u.SourceText &&
                        int.TryParse(u.StableUnitKey.Split('|').LastOrDefault(), out _))
            .ToDictionary(u => int.Parse(u.StableUnitKey.Split('|').Last()), u => u.TargetText);

        if (pexEdits.Count == 0)
            return 0;

        PexDocument pexDoc = PexCallSiteAnalyzer.AnalyzeFile(branch.SourcePexPath!, allowlist);
        string outPex = Path.Combine(branchDir, "scripts", Path.GetFileName(branch.SourcePexPath!));
        PexSurgicalPatcher.WritePatchedFile(pexDoc, pexEdits, outPex);
        return 1;
    }

    #endregion
}
