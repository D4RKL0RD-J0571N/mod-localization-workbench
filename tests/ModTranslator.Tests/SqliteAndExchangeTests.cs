using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Tests;

public sealed class SqliteAndExchangeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ModTranslatorTests_{Guid.NewGuid():N}");

    public SqliteAndExchangeTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void LocProjStore_EnforcesHitlGuard_AuditImmutability_AndFtsSearch()
    {
        string dbPath = Path.Combine(_tempDir, "test.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("p1", "Test Mod");
        long b1 = store.EnsureBranch("p1", "main", "Main", "1.0", isPrimary: true);

        ExtractedTranslationUnit unit = new(
            "CompanionQuestMod.esp:000100|INFO|NAM1|0", "CompanionQuestMod.esp:000100", "INFO", "CQ_Greet01", "NAM1", 0,
            StringTableKind.None, null, null, PexSafetyTier.Na, "Hello <Alias=Player>!", "hash1", null, null, null, 2000);
        store.ImportContainerBundle(b1, "CompanionQuestMod.esp", ContainerKind.Esp, 100, "sha1", 0, [], [unit], [], []);

        TranslationUnitRowDto saved = store.SaveHumanEdit("main", 1, "¡Hola <Alias=Player>!", "Reviewed", approve: true);
        Assert.Equal(HitlState.Approved, saved.HitlState);

        UnitPageResult fts = store.QueryUnitsPage(new UnitQueryFilter("main", SearchQuery: "Hola"));
        Assert.Equal(1, fts.TotalMatched);

        store.InsertAiCandidatesAsGateway("job-1", b1, "LM_STUDIO", "qwen2.5", 1, 50,
            [(1, "Candidate text", "note", true, "[]", 20, 10)]);

        using SqliteConnection raw = SchemaInitializer.OpenAndInitialize(dbPath);
        using (SqliteCommand cmd = raw.CreateCommand())
        {
            cmd.CommandText = "UPDATE session_actor_context SET actor_kind = 'AI_GATEWAY', allow_protected_edit = 0 WHERE singleton_id = 1; UPDATE translation_units SET target_text = 'Overwrite' WHERE unit_id = 1;";
            Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
        }

        using (SqliteCommand del = raw.CreateCommand())
        {
            del.CommandText = "DELETE FROM revision_log;";
            Assert.Throws<SqliteException>(() => del.ExecuteNonQuery());
        }
    }

    [Fact]
    public void DeterministicQaLinter_FlagsTagMismatch_AndExportProducesValidDsdAndFomod()
    {
        DeterministicQaLinter linter = new();
        IReadOnlyList<QaIssue> badTags = linter.Validate("INFO", "NAM1", StringTableKind.None, PexSafetyTier.Na, "Pay <Alias=Target> 50 gold.", "Paga 50 de oro.", 2000);
        Assert.Contains(badTags, i => i.RuleCode == "QA_TAG_PARITY" && i.Severity == QaSeverity.Error);

        string outDir = Path.Combine(_tempDir, "pkg");
        TranslationUnitRowDto row = new(1, "CompanionQuestMod.esp:000803|INFO|NAM1|0", "CompanionQuestMod.esp:000803", "INFO", "CQ_Info01",
            "NAM1", 0, StringTableKind.None, PexSafetyTier.Na, "Hello", "Hola", HitlState.Approved, UpstreamDiffStatus.Base,
            null, QaSeverity.Ok, "[]", null, null, null, null, "", "CompanionQuestMod.esp", DateTime.UtcNow.ToString("O"));

        int dsdCount = DsdJsonExporter.ExportPluginUnits("CompanionQuestMod.esp", "es", [row], outDir);
        Assert.Equal(1, dsdCount);
        Assert.True(File.Exists(Path.Combine(outDir, "SKSE", "Plugins", "DynamicStringDistributor", "CompanionQuestMod.esp", "CompanionQuestMod_es.json")));

        FomodManifestBuilder.WriteManifests(outDir, "Companion Quest", "Translator", "1.0.0", "https://example.invalid", "Desc", "CompanionQuestMod.esp",
            [new FomodBranchOption("2.0", "Desc", "02_v2", true)], "03_Optional_Assets");
        _ = XDocument.Load(Path.Combine(outDir, "fomod", "ModuleConfig.xml"));
    }
}
