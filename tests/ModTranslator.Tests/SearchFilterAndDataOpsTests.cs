using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Tests;

public sealed class SearchFilterAndDataOpsTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ModTranslatorDataOps_{Guid.NewGuid():N}");

    public SearchFilterAndDataOpsTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void SmartSearch_HandlesFormKeyPunctuationFts5_AndTargetPresenceFilters()
    {
        using LocProjStore store = SeedTestStore("search.locproj");

        Assert.Equal(1, store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "0039548A")).TotalMatched);
        Assert.Equal(1, store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "<Alias=Player>")).TotalMatched);
        Assert.Equal(1, store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "Dragón", SearchMode: SearchMode.Fts5)).TotalMatched);
        Assert.Equal(1, store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "CQ_Book\\d+", SearchMode: SearchMode.Regex, SearchScope: SearchScope.Identity)).TotalMatched);
        Assert.Throws<ArgumentException>(() => store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "[unclosed", SearchMode: SearchMode.Regex)));

        UnitPageResult sameAsSrc = store.QueryUnitsPage(new UnitQueryFilter("main", TargetPresence: TargetPresenceFilter.IdenticalToSource));
        Assert.Equal(1, sameAsSrc.TotalMatched);
        Assert.NotNull(sameAsSrc.RecordCounts);
        Assert.True(sameAsSrc.RecordCounts!["INFO"] >= 1);
    }

    [Fact]
    public void BatchFindReplaceClean_AndUnlock_PreserveTagsAndRespectHitlGuards()
    {
        using LocProjStore store = SeedTestStore("ops.locproj");
        store.TransitionHitlState("main", 1, HitlState.Locked);

        FindReplaceRequest badTagReq = new(
            "main", BatchScopeKind.CurrentFilter, null, new UnitQueryFilter("main"),
            ReplaceTargetField.TargetText, "<Alias=Player>", "Jugador", EnforcePlaceholderParity: true, DryRun: true);
        DataOperationResult guarded = store.ExecuteFindReplace(badTagReq);
        Assert.Equal(0, guarded.ModifiedCount);
        Assert.True(guarded.SkippedProtectedCount >= 1);

        BatchCleanRequest cleanReq = new(
            "main", BatchScopeKind.CurrentFilter, null, new UnitQueryFilter("main"),
            new CleanUnitsOptions(TrimWhitespace: true, CollapseSpaces: true, NormalizeTypography: true, ClearIdenticalToSource: true),
            AllowApprovedEdit: false, DryRun: false);
        DataOperationResult cleaned = store.ExecuteBatchClean(cleanReq);
        Assert.True(cleaned.ModifiedCount >= 2);

        TranslationUnitRowDto bookRow = store.GetUnitInspector("main", 2).Unit;
        Assert.Equal("El Dragón \"vuela\"...", bookRow.TargetText);

        TranslationUnitRowDto sameRow = store.GetUnitInspector("main", 3).Unit;
        Assert.Equal(HitlState.Untranslated, sameRow.HitlState);
        Assert.Equal(string.Empty, sameRow.TargetText);

        DataOperationResult unlocked = store.ExecuteBulkStateTransition(
            new BulkStateTransitionRequest("main", BatchScopeKind.SelectedIds, [1], null, BulkTransitionAction.Unlock));
        Assert.Equal(1, unlocked.ModifiedCount);
        Assert.Equal(HitlState.Approved, store.GetUnitInspector("main", 1).Unit.HitlState);
    }

    private LocProjStore SeedTestStore(string fileName)
    {
        LocProjStore store = new(Path.Combine(_tempDir, fileName));
        store.EnsureProject("p1", "Search & Ops Test");
        long b1 = store.EnsureBranch("p1", "main", "Main", "1.0", isPrimary: true);

        ExtractedTranslationUnit[] units =
        [
            new("Mod.esp:0039548A|INFO|NAM1|0", "Mod.esp:0039548A", "INFO", "CQ_Greet01", "NAM1", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "Hail <Alias=Player>!", "h1", null, null, null, 2000),
            new("Mod.esp:0039548B|BOOK|DESC|0", "Mod.esp:0039548B", "BOOK", "CQ_Book02", "DESC", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "The Dragon flies.", "h2", null, null, null, null),
            new("Mod.esp:0039548C|MISC|FULL|0", "Mod.esp:0039548C", "MISC", "CQ_Misc03", "FULL", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Key", "h3", null, null, null, null)
        ];
        store.ImportContainerBundle(b1, "Mod.esp", ContainerKind.Esp, 128, "sha", 0, [], units, [], []);
        store.SaveHumanEdit("main", 1, "¡Salve <Alias=Player>!", "Approved greet", approve: true);
        store.SaveHumanEdit("main", 2, "  El   Dragón  \u201Cvuela\u201D\u2026  ", "Needs clean", approve: false);
        store.SaveHumanEdit("main", 3, "Iron Key", "Identical", approve: false);
        return store;
    }
}
