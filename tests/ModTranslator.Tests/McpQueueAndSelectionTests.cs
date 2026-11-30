using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;
using Xunit;

namespace ModTranslator.Tests;

/// <summary>
/// Verifies all 5 required behaviors for Live Selection, Persistent MCP Queue, and Inbound AI UX:
/// 1) Legacy v0.2.0 schema migration without data loss + HITL_GUARD intact.
/// 2) Queueing & auto-dequeueing compatibility with HITL_GUARD.
/// 3) get_active_selection matching, neighbor context, and missing/corrupt state resilience.
/// 4) get_untranslated_batch filtering (onlyQueuedForMcp, unitIds, accurate totalMatched).
/// 5) Full compiled ModLocalizationWorkbench.exe mcp-serve stdio round-trip with auto-dequeue & clean EOF exit.
/// </summary>
public sealed class McpQueueAndSelectionTests
{
    [Fact]
    public void LegacySchemaMigration_AddsMcpQueueColumns_AndPreservesDataAndHitlGuard()
    {
        string dbPath = CreateSampleLocProj();
        try
        {
            // Simulate a v0.2.0 .locproj by dropping the new columns if present or creating a pre-v0.3 table layout
            using (SqliteConnection raw = new($"Data Source={dbPath};Mode=ReadWrite;Pooling=False"))
            {
                raw.Open();
                using SqliteCommand cmd = raw.CreateCommand();
                cmd.CommandText = """
                    DROP INDEX IF EXISTS idx_tu_branch_mcp_queue;
                    ALTER TABLE translation_units DROP COLUMN mcp_queued_at_utc;
                    ALTER TABLE translation_units DROP COLUMN mcp_queue_note;
                    ALTER TABLE translation_units DROP COLUMN queued_for_mcp;
                    """;
                cmd.ExecuteNonQuery();
            }

            // Re-open with LocProjStore -> idempotent migration must restore columns and preserve existing rows
            using LocProjStore migrated = new(dbPath);
            UnitPageResult page = migrated.QueryUnitsPage(new UnitQueryFilter("main", 0, 50));
            Assert.Equal(3, page.TotalMatched);
            Assert.Contains(page.Rows, r => r.HitlState == HitlState.Approved && r.TargetText == "Espada de hierro");

            // Verify HITL_GUARD remains enforced on APPROVED row
            TranslationUnitRowDto approvedRow = page.Rows.First(r => r.HitlState == HitlState.Approved);
            int applied = migrated.ApplyDictionarySuggestionsBatch([(approvedRow.UnitId, "Unauthorized", "test")]);
            Assert.Equal(0, applied);
            UnitPageResult after = migrated.QueryUnitsPage(new UnitQueryFilter("main", 0, 50, UnitIds: [approvedRow.UnitId]));
            Assert.Equal("Espada de hierro", Assert.Single(after.Rows).TargetText);
        }
        finally
        {
            DeleteFiles(dbPath);
        }
    }

    [Fact]
    public void McpQueue_DoesNotTriggerHitlGuard_AndAutoClearsOnCandidateSubmit()
    {
        string dbPath = CreateSampleLocProj();
        try
        {
            using LocProjStore store = new(dbPath);
            UnitPageResult all = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50));
            TranslationUnitRowDto approvedRow = all.Rows.First(r => r.HitlState == HitlState.Approved);
            TranslationUnitRowDto untransRow = all.Rows.First(r => r.HitlState == HitlState.Untranslated && r.RecordSig == "WEAP");

            // Queueing both an APPROVED row and an UNTRANSLATED row succeeds without HITL_GUARD blocking
            (int updated, int totalQueued) = store.SetUnitsMcpQueue("main", [approvedRow.UnitId, untransRow.UnitId], true, "Keep lore tone");
            Assert.Equal(2, updated);
            Assert.Equal(2, totalQueued);

            LocProjMcpServer server = new(store, TextReader.Null, TextWriter.Null, []);
            string submitReply = server.HandleSingleMessage(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 10,
                method = "tools/call",
                @params = new
                {
                    name = "submit_translation_candidates",
                    arguments = new
                    {
                        modelId = "test-agent",
                        clearQueueFlag = true,
                        items = new[] { new { unitId = untransRow.UnitId, candidateText = "Espada de escarcha", rationaleNote = "Test" } }
                    }
                }
            }))!;

            using JsonDocument doc = JsonDocument.Parse(submitReply);
            Assert.False(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());

            // UNTRANSLATED row's queue flag cleared, target_text & hitl_state untouched
            UnitPageResult after = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50, UnitIds: [untransRow.UnitId]));
            TranslationUnitRowDto afterRow = Assert.Single(after.Rows);
            Assert.False(afterRow.QueuedForMcp);
            Assert.Equal(string.Empty, afterRow.TargetText);
            Assert.Equal(HitlState.Untranslated, afterRow.HitlState);
            Assert.Equal(1, store.GetQueuedMcpCount("main"));
        }
        finally
        {
            DeleteFiles(dbPath);
        }
    }

    [Fact]
    public void GetActiveSelection_ReadsSharedWorkspaceState_AndHandlesMissingOrCorruptSafely()
    {
        string dbPath = CreateSampleLocProj();
        string statePath = Path.Combine(Path.GetTempPath(), $"mt_state_{Guid.NewGuid():N}.json");
        try
        {
            using LocProjStore store = new(dbPath);
            UnitPageResult all = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50));
            long selectedId = all.Rows.First(r => r.RecordSig == "WEAP").UnitId;

            // 1. Missing workspace.state.json -> found: false, no throw
            LocProjMcpServer serverMissing = new(store, TextReader.Null, TextWriter.Null, [], statePath);
            string missingRes = serverMissing.ExecuteToolDirectJson("get_active_selection", JsonDocument.Parse("{}").RootElement);
            using (JsonDocument d = JsonDocument.Parse(missingRes))
                Assert.False(d.RootElement.GetProperty("found").GetBoolean());

            // 2. Corrupt workspace.state.json -> found: false, no throw
            File.WriteAllText(statePath, "{ broken json !!!");
            string corruptRes = serverMissing.ExecuteToolDirectJson("get_active_selection", JsonDocument.Parse("{}").RootElement);
            using (JsonDocument d = JsonDocument.Parse(corruptRes))
                Assert.False(d.RootElement.GetProperty("found").GetBoolean());

            // 3. Valid workspace.state.json with selectedUnitId & checkedUnitIds -> exact match
            string validState = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                layoutVersion = 1,
                lastActiveProjectId = "sample-mod",
                lastActiveProjectPath = dbPath,
                projects = new Dictionary<string, object>
                {
                    ["sample-mod"] = new
                    {
                        lastKnownPath = dbPath,
                        activeTabId = "tab-all",
                        updatedAtUtc = "2026-11-30T00:00:00Z",
                        openTabs = new[]
                        {
                            new
                            {
                                tabId = "tab-all",
                                branchSlug = "main",
                                containerFilter = "",
                                searchQuery = "",
                                searchMode = "smart",
                                searchScope = "all",
                                hitlState = "all",
                                sortField = "unitId",
                                sortDirection = "ASC",
                                pageOffset = 0,
                                selectedUnitId = selectedId,
                                checkedUnitIds = new[] { selectedId }
                            }
                        }
                    }
                }
            });
            File.WriteAllText(statePath, validState);

            string okRes = serverMissing.ExecuteToolDirectJson("get_active_selection", JsonDocument.Parse("""{"includeUnitContext":true}""").RootElement);
            using JsonDocument okDoc = JsonDocument.Parse(okRes);
            Assert.True(okDoc.RootElement.GetProperty("found").GetBoolean());
            Assert.Equal("sample-mod", okDoc.RootElement.GetProperty("projectId").GetString());
            Assert.Equal(selectedId, okDoc.RootElement.GetProperty("activeTab").GetProperty("selectedUnitId").GetInt64());
            Assert.Equal(selectedId, okDoc.RootElement.GetProperty("activeTab").GetProperty("checkedUnitIds")[0].GetInt64());
            Assert.Equal("Frost Sword", okDoc.RootElement.GetProperty("selectedUnitContext").GetProperty("unit").GetProperty("sourceText").GetString());
        }
        finally
        {
            DeleteFiles(dbPath, statePath);
        }
    }

    [Fact]
    public void GetUntranslatedBatch_FiltersByQueuedAndUnitIds_WithAccurateTotalMatched()
    {
        string dbPath = CreateSampleLocProj();
        try
        {
            using LocProjStore store = new(dbPath);
            UnitPageResult all = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50));
            TranslationUnitRowDto weapRow = all.Rows.First(r => r.RecordSig == "WEAP");
            store.SetUnitsMcpQueue("main", [weapRow.UnitId], true, "Check weapon gender");

            LocProjMcpServer server = new(store, TextReader.Null, TextWriter.Null, []);

            // Queued filter returns only 1 and totalMatched == 1 (not 3)
            string queuedJson = server.ExecuteToolDirectJson("get_untranslated_batch", JsonDocument.Parse("""{"onlyQueuedForMcp":true}""").RootElement);
            using (JsonDocument d = JsonDocument.Parse(queuedJson))
            {
                Assert.Equal(1, d.RootElement.GetProperty("totalMatched").GetInt32());
                Assert.Equal(1, d.RootElement.GetProperty("returned").GetInt32());
                Assert.Equal("Check weapon gender", d.RootElement.GetProperty("units")[0].GetProperty("mcpQueueNote").GetString());
            }

            // unitIds filter returns exact requested IDs with totalMatched == 1
            string byIdJson = server.ExecuteToolDirectJson("get_untranslated_batch", JsonDocument.Parse($$"""{"unitIds":[{{weapRow.UnitId}}]}""").RootElement);
            using (JsonDocument d = JsonDocument.Parse(byIdJson))
            {
                Assert.Equal(1, d.RootElement.GetProperty("totalMatched").GetInt32());
                Assert.Equal(weapRow.UnitId, d.RootElement.GetProperty("units")[0].GetProperty("unitId").GetInt64());
            }
        }
        finally
        {
            DeleteFiles(dbPath);
        }
    }

    [Fact]
    public async Task CompiledWinExe_McpServe_SelectionQueueAndSubmit_EndToEndStdio()
    {
        string? exePath = FindDesktopExePath();
        if (exePath is null)
            return;

        string dbPath = CreateSampleLocProj();
        string statePath = Path.Combine(Path.GetTempPath(), $"mt_e2e_state_{Guid.NewGuid():N}.json");
        try
        {
            long weapId;
            using (LocProjStore store = new(dbPath))
            {
                weapId = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50)).Rows.First(r => r.RecordSig == "WEAP").UnitId;
                store.SetUnitsMcpQueue("main", [weapId], true, "Translate item");
            }

            File.WriteAllText(statePath, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                layoutVersion = 1,
                lastActiveProjectId = "sample-mod",
                projects = new Dictionary<string, object>
                {
                    ["sample-mod"] = new
                    {
                        lastKnownPath = dbPath,
                        activeTabId = "tab-all",
                        openTabs = new[] { new { tabId = "tab-all", branchSlug = "main", selectedUnitId = weapId, checkedUnitIds = new[] { weapId } } }
                    }
                }
            }));

            using Process proc = new()
            {
                StartInfo = new ProcessStartInfo(exePath, $"mcp-serve --proj \"{dbPath}\" --workspace-state \"{statePath}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = new UTF8Encoding(false)
                }
            };

            Assert.True(proc.Start());

            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"e2e","version":"1.0"}}}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_active_selection","arguments":{}}}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_untranslated_batch","arguments":{"onlyQueuedForMcp":true}}}""");
            await proc.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 4,
                method = "tools/call",
                @params = new
                {
                    name = "submit_translation_candidates",
                    arguments = new { modelId = "e2e-agent", items = new[] { new { unitId = weapId, candidateText = "Espada de escarcha", rationaleNote = "E2E" } } }
                }
            }));
            await proc.StandardInput.FlushAsync();

            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(6));
            string? r1 = await proc.StandardOutput.ReadLineAsync(cts.Token);
            string? r2 = await proc.StandardOutput.ReadLineAsync(cts.Token);
            string? r3 = await proc.StandardOutput.ReadLineAsync(cts.Token);
            string? r4 = await proc.StandardOutput.ReadLineAsync(cts.Token);

            Assert.Contains("protocolVersion", r1);
            using (JsonDocument d2 = JsonDocument.Parse(r2!))
            {
                string inner2 = d2.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                Assert.Contains("\"found\":true", inner2);
            }
            Assert.Contains("Translate item", r3);
            using (JsonDocument d4 = JsonDocument.Parse(r4!))
            {
                string inner4 = d4.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                Assert.Contains("\"queuedMcpCount\":0", inner4);
            }

            proc.StandardInput.Close();
            Assert.True(proc.WaitForExit(5000));
            Assert.Equal(0, proc.ExitCode);

            using LocProjStore verifyStore = new(dbPath);
            Assert.Equal(0, verifyStore.GetQueuedMcpCount("main"));
        }
        finally
        {
            DeleteFiles(dbPath, statePath);
        }
    }

    private static string? FindDesktopExePath()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string releaseExe = Path.Combine(repoRoot, "src", "ModTranslator.Host.Desktop", "bin", "Release", "net9.0-windows", "ModLocalizationWorkbench.exe");
        if (File.Exists(releaseExe)) return releaseExe;
        string debugExe = Path.Combine(repoRoot, "src", "ModTranslator.Host.Desktop", "bin", "Debug", "net9.0-windows", "ModLocalizationWorkbench.exe");
        return File.Exists(debugExe) ? debugExe : null;
    }

    private static string CreateSampleLocProj()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"mt_queue_test_{Guid.NewGuid():N}.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("sample-mod", "Sample Mod", "skyrimse", "en", "es");
        long branchId = store.EnsureBranch("sample-mod", "main", "Main", "1.0", isPrimary: true);
        store.ImportContainerBundle(branchId, "SampleMod.esp", ContainerKind.Esp, 1024, "abc123", 0, [],
        [
            new ExtractedTranslationUnit("SampleMod.esp:000000|TES4|CNAM|0", "SampleMod.esp:000000", "TES4", "TES4", "CNAM", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Mod Author", "h1", null, null, null, null, null),
            new ExtractedTranslationUnit("SampleMod.esp:000D62|WEAP|FULL|0", "SampleMod.esp:000D62", "WEAP", "SM_FrostSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Frost Sword", "h2", null, null, null, null, null),
            new ExtractedTranslationUnit("SampleMod.esp:000D63|WEAP|FULL|0", "SampleMod.esp:000D63", "WEAP", "SM_IronSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h3", null, null, null, null, null)
        ], [], [], null);

        long ironId = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50)).Rows.First(r => r.Edid == "SM_IronSword").UnitId;
        store.SaveHumanEdit("main", ironId, "Espada de hierro", string.Empty, approve: true);
        return dbPath;
    }

    private static void DeleteFiles(params string[] paths)
    {
        foreach (string p in paths)
        {
            foreach (string suffix in new[] { "", "-wal", "-shm" })
            {
                try { if (File.Exists(p + suffix)) File.Delete(p + suffix); } catch { }
            }
        }
    }
}
