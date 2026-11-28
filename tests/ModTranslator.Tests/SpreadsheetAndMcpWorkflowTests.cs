using System.Text.Json;
using ModTranslator.AiGateway;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Qa;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Tests;

public sealed class SpreadsheetAndMcpWorkflowTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ModTranslatorSheet_{Guid.NewGuid():N}");

    public SpreadsheetAndMcpWorkflowTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void QaTokens_ThinkStripping_AndPexGmstAllowlist_BehaveDeterministically()
    {
        DeterministicQaLinter linter = new();
        Assert.Empty(linter.Validate("PEX_", "UI_LITERAL", StringTableKind.Pex, PexSafetyTier.Tier1UiSafe, "Rate: {0}%", "Tasa: {0}%", null));
        IReadOnlyList<QaIssue> bad = linter.Validate("PEX_", "UI_LITERAL", StringTableKind.Pex, PexSafetyTier.Tier1UiSafe, "Rate: {0}%", "Tasa: %", null);
        Assert.Contains(bad, i => i.RuleCode == "QA_TAG_PARITY" && i.Severity == QaSeverity.Error);

        IReadOnlyList<AiStructuredTranslationItem> items = StructuredJsonExtractor.ExtractItems(
            "<think>Internal reasoning about {0}%</think>\n```json\n{\"translations\":[{\"unit_id\":5,\"translated_text\":\"Tasa: {0}%\",\"notes\":\"ok\"}]}\n```");
        Assert.Single(items);
        Assert.Equal(5, items[0].UnitId);

        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        Assert.True(allowlist.IsTier3StructuralCall("SetGameSettingFloat"));
        Assert.True(allowlist.IsTier3StructuralCall("SetINIFloat"));
    }

    [Fact]
    public void CopySourceAndApprove_OmittedFromDsd_IncludedInDelimitedAndProgress()
    {
        using LocProjStore store = SeedSpreadsheetStore("copy_source.locproj");

        DataOperationResult res = store.ExecuteBulkStateTransition(new BulkStateTransitionRequest(
            "v1", BatchScopeKind.SelectedIds, [3], null, BulkTransitionAction.CopySourceAndApprove));
        Assert.Equal(1, res.ModifiedCount);

        TranslationUnitRowDto npc = store.GetUnitInspector("v1", 3).Unit;
        Assert.Equal("Elara", npc.TargetText);
        Assert.Equal(HitlState.Approved, npc.HitlState);

        BranchSummaryDto summary = store.GetProjectSummary().Branches.First(b => b.BranchSlug == "v1");
        Assert.True(summary.ApprovedUnits >= 1);

        IReadOnlyList<TranslationUnitRowDto> exportUnits = store.LoadExportUnits("v1", new HashSet<HitlState> { HitlState.Approved });
        string dsdDir = Path.Combine(_tempDir, "dsd");
        int dsdCount = DsdJsonExporter.ExportPluginUnits("CompanionQuestMod.esp", "es", exportUnits, dsdDir);
        Assert.Equal(0, dsdCount);

        string csvPath = Path.Combine(_tempDir, "export.csv");
        int csvCount = InterchangeCodecs.ExportDelimited(csvPath, exportUnits, ',');
        Assert.Equal(1, csvCount);
        Assert.Contains("Elara", File.ReadAllText(csvPath));
    }

    [Fact]
    public void SpreadsheetPropagate_FillDown_Paste_ColumnFilters_AndUndo_WorkEndToEnd()
    {
        using LocProjStore store = SeedSpreadsheetStore("sheet.locproj");
        store.SaveHumanEdit("v1", 1, "Espada de hierro", "", approve: true);

        PropagateSameSourceResult prop = store.PropagateIdenticalSources(new PropagateSameSourceRequest("v1", SeedUnitId: 1, AcrossAllBranches: true, ApprovePropagated: true));
        Assert.Equal(2, prop.FilledCount);
        Assert.Equal(2, prop.BranchesTouched);
        Assert.Equal("Espada de hierro", store.GetUnitInspector("v1", 2).Unit.TargetText);
        Assert.Equal("Espada de hierro", store.GetUnitInspector("v2", 5).Unit.TargetText);

        DataOperationResult fillDown = store.ExecuteFillDown(new FillDownRequest("v1", [1, 4], ApproveApplied: false));
        Assert.Equal(0, fillDown.ModifiedCount);
        Assert.Equal(1, fillDown.SkippedQaGuardCount); // unit 4 has <Alias=Player>, fill value lacks it

        string pasteTsv = "StableUnitKey\tTargetText\nCompanionQuestMod.esp:00001003|NPC_|FULL|0\tElara\nCompanionQuestMod.esp:00001004|INFO|NAM1|0\t\"Salve\n<Alias=Player>\"";
        DataOperationResult dry = store.ExecuteSpreadsheetPaste(new SpreadsheetPasteRequest("v1", SpreadsheetPasteMode.KeyedRows, pasteTsv, ApproveApplied: true, DryRun: true));
        Assert.Equal(2, dry.ModifiedCount);
        Assert.Equal(string.Empty, store.GetUnitInspector("v1", 4).Unit.TargetText);

        DataOperationResult applied = store.ExecuteSpreadsheetPaste(new SpreadsheetPasteRequest("v1", SpreadsheetPasteMode.KeyedRows, pasteTsv, ApproveApplied: true, DryRun: false));
        Assert.Equal(2, applied.ModifiedCount);
        Assert.Equal("Salve\n<Alias=Player>", store.GetUnitInspector("v1", 4).Unit.TargetText);
        Assert.Equal(HitlState.Approved, store.GetUnitInspector("v1", 4).Unit.HitlState);

        UnitPageResult colFiltered = store.QueryUnitsPage(new UnitQueryFilter("v1", RecordFilter: "NPC_:FULL", TargetFilter: "Elara"));
        Assert.Equal(1, colFiltered.TotalMatched);

        UndoOperationResult undo = store.UndoLastOperation("v1");
        Assert.Equal(2, undo.RevertedCount);
        Assert.Equal(string.Empty, store.GetUnitInspector("v1", 4).Unit.TargetText);
        Assert.Equal(HitlState.Untranslated, store.GetUnitInspector("v1", 4).Unit.HitlState);
    }

    [Fact]
    public void McpServerTools_BatchFetch_AssetQa_AndBranchQa_RespectHitlGuards()
    {
        using LocProjStore store = SeedSpreadsheetStore("mcp_tools.locproj");
        store.UpsertAssetTask(1, @"textures\posters\Banner01.dds", "DDS_TEXTURE", "sha", "", "", "PENDING_TRANSCRIPTION", "Check");
        store.SaveHumanEdit("v1", 3, "Elara", "Keep", approve: true);

        LocProjMcpServer server = new(store);
        string batchJson = server.ExecuteToolDirectJson("get_batch_for_translation", JsonDocument.Parse("""{"branchSlug":"v1","limit":10}""").RootElement);
        Assert.Contains("Iron Sword", batchJson);
        Assert.DoesNotContain("\"unitId\":3", batchJson);

        string assetJson = server.ExecuteToolDirectJson("update_asset_task", JsonDocument.Parse("""{"branchSlug":"v1","assetTaskId":1,"transcribedSourceText":"Tavern","approvedTargetText":"Taberna","qaStatus":"TEXT_APPROVED","notes":"ok"}""").RootElement);
        Assert.Contains("TEXT_APPROVED", assetJson);

        string qaJson = server.ExecuteToolDirectJson("run_branch_qa", JsonDocument.Parse("""{"branchSlug":"v1"}""").RootElement);
        Assert.Contains("\"checkedCount\":", qaJson);
    }

    private LocProjStore SeedSpreadsheetStore(string fileName)
    {
        LocProjStore store = new(Path.Combine(_tempDir, fileName));
        store.EnsureProject("p1", "Spreadsheet Test");
        long b1 = store.EnsureBranch("p1", "v1", "v1.0", "1.0", isPrimary: false);
        long b2 = store.EnsureBranch("p1", "v2", "v2.0", "2.0", isPrimary: true);

        ExtractedTranslationUnit[] v1Units =
        [
            new("CompanionQuestMod.esp:00001001|WEAP|FULL|0", "CompanionQuestMod.esp:00001001", "WEAP", "CQ_Sword1", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "hash_sword", null, null, null, null),
            new("CompanionQuestMod.esp:00001002|WEAP|FULL|0", "CompanionQuestMod.esp:00001002", "WEAP", "CQ_Sword2", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "hash_sword", null, null, null, null),
            new("CompanionQuestMod.esp:00001003|NPC_|FULL|0", "CompanionQuestMod.esp:00001003", "NPC_", "CQ_Elara", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Elara", "hash_elara", null, null, null, null),
            new("CompanionQuestMod.esp:00001004|INFO|NAM1|0", "CompanionQuestMod.esp:00001004", "INFO", "CQ_Info4", "NAM1", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Hail <Alias=Player>", "hash_hail", null, null, null, 2000)
        ];
        ExtractedTranslationUnit[] v2Units =
        [
            new("CompanionQuestMod.esp:00001001|WEAP|FULL|0", "CompanionQuestMod.esp:00001001", "WEAP", "CQ_Sword1", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "hash_sword", null, null, null, null)
        ];

        store.ImportContainerBundle(b1, "CompanionQuestMod.esp", ContainerKind.Esp, 100, "sha1", 0, [], v1Units, [], []);
        store.ImportContainerBundle(b2, "CompanionQuestMod.esp", ContainerKind.Esp, 100, "sha2", 0, [], v2Units, [], []);
        return store;
    }
}
