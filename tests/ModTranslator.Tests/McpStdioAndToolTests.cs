using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;
using Xunit;

namespace ModTranslator.Tests;

/// <summary>
/// Regression tests for the v0.2.0 MCP & CLI diagnostic report:
/// interactive WinExe stdio handshake/EOF exit, primary-branch fallback, camelCase + snake_case compatibility,
/// <c>get_untranslated_batch</c> enrichment, and structured CLI error handling.
/// </summary>
public sealed class McpStdioAndToolTests
{
    [Fact]
    public void McpServer_DefaultPrimaryBranch_UntranslatedBatch_AndCamelCaseSubmit_WorkEndToEnd()
    {
        string dbPath = CreateSampleLocProj();
        try
        {
            using LocProjStore store = new(dbPath);
            LocProjMcpServer server = new(store, TextReader.Null, TextWriter.Null, []);

            // 1. search_units without branchSlug defaults to primary branch
            string searchReply = server.HandleSingleMessage("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_units","arguments":{"limit":5}}}""")!;
            using (JsonDocument doc = JsonDocument.Parse(searchReply))
            {
                Assert.False(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
                string inner = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument innerDoc = JsonDocument.Parse(inner);
                Assert.True(innerDoc.RootElement.GetProperty("totalMatched").GetInt32() >= 2);
            }

            // 2. get_untranslated_batch skips TES4 by default and bundles dialogue/glossary context
            string batchReply = server.HandleSingleMessage("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_untranslated_batch","arguments":{"limit":10}}}""")!;
            long targetUnitId;
            using (JsonDocument doc = JsonDocument.Parse(batchReply))
            {
                string inner = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument innerDoc = JsonDocument.Parse(inner);
                var units = innerDoc.RootElement.GetProperty("units").EnumerateArray().ToList();
                Assert.DoesNotContain(units, u => u.GetProperty("record").GetString()!.StartsWith("TES4:", StringComparison.Ordinal));
                Assert.Contains(units, u => u.GetProperty("record").GetString() == "WEAP:FULL");
                targetUnitId = units.First(u => u.GetProperty("record").GetString() == "WEAP:FULL").GetProperty("unitId").GetInt64();
            }

            // 3. submit_translation_candidates accepts canonical camelCase without branchSlug
            string submitCamel = server.HandleSingleMessage(JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = 3,
                method = "tools/call",
                @params = new
                {
                    name = "submit_translation_candidates",
                    arguments = new
                    {
                        modelId = "test-llm",
                        items = new[]
                        {
                            new { unitId = targetUnitId, candidateText = "Espada de escarcha", rationaleNote = "Canonical weapon name" }
                        }
                    }
                }
            }))!;
            using (JsonDocument doc = JsonDocument.Parse(submitCamel))
            {
                Assert.False(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
                string inner = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using JsonDocument innerDoc = JsonDocument.Parse(inner);
                Assert.Equal(1, innerDoc.RootElement.GetProperty("candidatesStored").GetInt32());
            }

            // 4. Invalid payload returns clean isError=true instead of NullReferenceException
            string invalidReply = server.HandleSingleMessage("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"submit_translation_candidates","arguments":{"items":[{"unitId":1}]}}}""")!;
            using (JsonDocument doc = JsonDocument.Parse(invalidReply))
            {
                Assert.True(doc.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
                string msg = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                Assert.Contains("candidateText", msg, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            DeleteDbFiles(dbPath);
        }
    }

    [Fact]
    public async Task CompiledWinExe_McpServe_RespondsWhileStdinStaysOpen_AndExitsZeroOnEof()
    {
        string? exePath = FindDesktopExePath();
        if (exePath is null)
            return; // Only runs when Desktop host has been built in the same configuration

        string dbPath = CreateSampleLocProj();
        try
        {
            using Process proc = new()
            {
                StartInfo = new ProcessStartInfo(exePath, $"mcp-serve --proj \"{dbPath}\"")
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

            // 1. Send initialize while keeping stdin OPEN
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"xunit","version":"1.0"}}}""");
            await proc.StandardInput.FlushAsync();

            string? initLine = await ReadLineWithTimeoutAsync(proc.StandardOutput, TimeSpan.FromSeconds(5));
            Assert.NotNull(initLine);
            Assert.Contains("\"protocolVersion\":\"2024-11-05\"", initLine);

            // 2. Send notification + tools/list while keeping stdin OPEN
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
            await proc.StandardInput.FlushAsync();

            string? listLine = await ReadLineWithTimeoutAsync(proc.StandardOutput, TimeSpan.FromSeconds(5));
            Assert.NotNull(listLine);
            Assert.Contains("get_untranslated_batch", listLine);

            // 3. Send tools/call while keeping stdin OPEN
            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_untranslated_batch","arguments":{"limit":5}}}""");
            await proc.StandardInput.FlushAsync();

            string? callLine = await ReadLineWithTimeoutAsync(proc.StandardOutput, TimeSpan.FromSeconds(5));
            Assert.NotNull(callLine);
            Assert.Contains("WEAP:FULL", callLine);

            // 4. Close stdin -> process must exit cleanly with code 0
            proc.StandardInput.Close();
            bool exited = proc.WaitForExit(5000);
            Assert.True(exited, "ModLocalizationWorkbench.exe mcp-serve did not exit on stdin EOF.");
            Assert.Equal(0, proc.ExitCode);
        }
        finally
        {
            DeleteDbFiles(dbPath);
        }
    }

    private static async Task<string?> ReadLineWithTimeoutAsync(StreamReader reader, TimeSpan timeout)
    {
        using CancellationTokenSource cts = new(timeout);
        return await reader.ReadLineAsync(cts.Token);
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
        string dbPath = Path.Combine(Path.GetTempPath(), $"mt_mcp_test_{Guid.NewGuid():N}.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("sample-mod", "Sample Mod", "skyrimse", "en", "es");
        long branchId = store.EnsureBranch("sample-mod", "main", "Main", "1.0", isPrimary: true);
        store.UpsertGlossaryTerm("sample-mod", "Frost", "Escarcha", GlossaryTermKind.Preferred, "ANY", "Canonical");
        store.ImportContainerBundle(branchId, "SampleMod.esp", ContainerKind.Esp, 1024, "abc123", 0, [],
        [
            new ExtractedTranslationUnit("SampleMod.esp:000000|TES4|CNAM|0", "SampleMod.esp:000000", "TES4", "TES4", "CNAM", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Mod Author", "h1", null, null, null, null, null),
            new ExtractedTranslationUnit("SampleMod.esp:000D62|WEAP|FULL|0", "SampleMod.esp:000D62", "WEAP", "SM_FrostSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Frost Sword", "h2", null, null, null, null, null)
        ], [], [], null);
        return dbPath;
    }

    private static void DeleteDbFiles(string dbPath)
    {
        foreach (string suffix in new[] { "", "-wal", "-shm" })
        {
            try { if (File.Exists(dbPath + suffix)) File.Delete(dbPath + suffix); } catch { }
        }
    }
}
