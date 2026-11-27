using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModTranslator.AiGateway;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Tests;

public sealed class DynamicAiAndMcpTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"ModTranslatorMcp_{Guid.NewGuid():N}");

    public DynamicAiAndMcpTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void LegacySchemaMigration_AllowsMcpAndCliProviderKinds_AndExtractsFencedJson()
    {
        string dbPath = Path.Combine(_tempDir, "legacy.locproj");
        CreateLegacyAiJobsTable(dbPath);

        using LocProjStore store = new(dbPath);
        store.EnsureProject("p1", "Migration Mod");
        long b1 = store.EnsureBranch("p1", "main", "Main", "1.0", isPrimary: true);
        store.ImportContainerBundle(b1, "Mod.esp", ContainerKind.Esp, 100, "sha", 0, [],
            [new ExtractedTranslationUnit("Mod.esp:000010|MISC|FULL|0", "Mod.esp:000010", "MISC", "M_Test", "FULL", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "Gold Coin", "h1", null, null, null, null)], [], []);

        Assert.Equal("LM_STUDIO", AiProviderMappings.ToDbProviderKind(AiProviderKind.LmStudio));
        store.InsertAiCandidatesAsGateway("job-cli", b1, AiProviderMappings.ToDbProviderKind(AiProviderKind.CliAgent), "cli-model",
            1, 20, [(1, "Moneda de oro", "CLI test", true, "[]", 10, 5)]);

        IReadOnlyList<AiCandidateDto> loaded = store.GetUnitInspector("main", 1).AiCandidates;
        Assert.Single(loaded);

        IReadOnlyList<AiStructuredTranslationItem> parsed = StructuredJsonExtractor.ExtractItems(
            "Here is the translation:\n```json\n{\"translations\":[{\"unit_id\":1,\"translated_text\":\"Moneda de oro\",\"notes\":\"ok\"}]}\n```");
        Assert.Single(parsed);
        Assert.Equal("Moneda de oro", parsed[0].TranslatedText);
    }

    [Fact]
    public async Task CliAgentProvider_ExecutesSubprocess_AndParsesStructuredJson()
    {
        string scriptPath = Path.Combine(_tempDir, OperatingSystem.IsWindows() ? "mock-cli.cmd" : "mock-cli.sh");
        string scriptBody = OperatingSystem.IsWindows()
            ? "@echo off\r\necho {\"translations\":[{\"unit_id\":7,\"translated_text\":\"Salud\",\"notes\":\"bat\"}]}\r\n"
            : "#!/bin/sh\necho '{\"translations\":[{\"unit_id\":7,\"translated_text\":\"Salud\",\"notes\":\"sh\"}]}'\n";
        File.WriteAllText(scriptPath, scriptBody);

        CliAgentProvider cli = new();
        AiBatchRequest req = new("main", AiProviderKind.CliAgent, string.Empty, "local", null, "en", "es", ["INFO"],
            CliCommand: scriptPath, CliArgsTemplate: string.Empty);
        AiProviderCallResult res = await cli.TranslateBatchAsync(req, "sys", "user", CancellationToken.None);

        Assert.Single(res.Items);
        Assert.Equal(7, res.Items[0].UnitId);
        Assert.Equal("Salud", res.Items[0].TranslatedText);
    }

    [Fact]
    public void BuiltInMcpServer_ListsTools_AndSubmitsGuardedCandidatesOnly()
    {
        string dbPath = Path.Combine(_tempDir, "mcp.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("p1", "MCP Mod");
        long b1 = store.EnsureBranch("p1", "main", "Main", "1.0", isPrimary: true);
        store.ImportContainerBundle(b1, "Mod.esp", ContainerKind.Esp, 100, "sha", 0, [],
        [
            new ExtractedTranslationUnit("Mod.esp:000010|INFO|NAM1|0", "Mod.esp:000010", "INFO", "Line1", "NAM1", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "Follow <Alias=Player>.", "h1", null, null, null, 2000),
            new ExtractedTranslationUnit("Mod.esp:000011|INFO|NAM1|0", "Mod.esp:000011", "INFO", "Line2", "NAM1", 0,
                StringTableKind.None, null, null, PexSafetyTier.Na, "Locked line.", "h2", null, null, null, 2000)
        ], [], []);
        store.SaveHumanEdit("main", 2, "Línea bloqueada.", "Human approved", approve: true);

        LocProjMcpServer server = new(store);
        string initReply = server.HandleSingleMessage("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""")!;
        Assert.Contains("mod-localization-workbench", initReply);

        string listReply = server.HandleSingleMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""")!;
        Assert.Contains("submit_translation_candidates", listReply);

        string callReply = server.HandleSingleMessage("""
            {"jsonrpc":"2.0","id":3,"method":"tools/call","params":{
              "name":"submit_translation_candidates",
              "arguments":{"branchSlug":"main","modelId":"mcp-test","items":[
                {"unit_id":1,"translated_text":"Sigue a <Alias=Player>.","notes":"good"},
                {"unit_id":2,"translated_text":"Overwrite attempt","notes":"blocked"}
              ]}
            }}
            """)!;
        using JsonDocument doc = JsonDocument.Parse(callReply);
        string textJson = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains("\"candidatesStored\":1", textJson);
        Assert.Contains("\"skippedProtected\":1", textJson);

        Assert.Equal("Línea bloqueada.", store.GetUnitInspector("main", 2).Unit.TargetText);
        Assert.Single(store.GetUnitInspector("main", 1).AiCandidates);
    }

    private static void CreateLegacyAiJobsTable(string dbPath)
    {
        using SqliteConnection conn = new($"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=False");
        conn.Open();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE project_meta (project_id TEXT PRIMARY KEY, name TEXT NOT NULL, game_id TEXT NOT NULL DEFAULT 'skyrimse', source_locale TEXT NOT NULL DEFAULT 'en', target_locale TEXT NOT NULL DEFAULT 'es', default_encoding TEXT NOT NULL DEFAULT 'utf8', schema_version INTEGER NOT NULL DEFAULT 1, created_at_utc TEXT NOT NULL, updated_at_utc TEXT NOT NULL);
            CREATE TABLE project_branches (branch_id INTEGER PRIMARY KEY AUTOINCREMENT, project_id TEXT NOT NULL REFERENCES project_meta(project_id) ON DELETE CASCADE, branch_slug TEXT NOT NULL UNIQUE, display_name TEXT NOT NULL, upstream_version TEXT NOT NULL, is_primary INTEGER NOT NULL DEFAULT 0, created_at_utc TEXT NOT NULL);
            CREATE TABLE ai_batch_jobs (
                job_id TEXT PRIMARY KEY,
                branch_id INTEGER NOT NULL REFERENCES project_branches(branch_id) ON DELETE CASCADE,
                provider_kind TEXT NOT NULL CHECK (provider_kind IN ('LM_STUDIO', 'OLLAMA', 'GEMINI', 'OPENAI_COMPAT')),
                model_id TEXT NOT NULL, prompt_template_ver TEXT NOT NULL, total_units INTEGER NOT NULL,
                completed_units INTEGER NOT NULL DEFAULT 0, estimated_input_tok INTEGER NOT NULL DEFAULT 0,
                actual_input_tok INTEGER NOT NULL DEFAULT 0, actual_output_tok INTEGER NOT NULL DEFAULT 0,
                status TEXT NOT NULL DEFAULT 'QUEUED', error_message TEXT, created_at_utc TEXT NOT NULL, updated_at_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }
}
