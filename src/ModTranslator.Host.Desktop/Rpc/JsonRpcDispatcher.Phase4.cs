using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModTranslator.Binary.Bethesda.Audio;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    private readonly VoiceFileLocator _voiceLocator = new();

    #region Phase 4B — Dialogue Audio (.FUZ / .XWM / .WAV) Resolution & Decoding

    private object ResolveUnitVoiceAudio(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        long unitId = p.GetProperty("unitId").GetInt64();
        UnitContextInspectorDto insp = store.GetUnitInspector(branchSlug, unitId);

        List<string> roots = CollectVoiceSearchRoots(store, branchSlug);
        VoiceAssetMatch? match = _voiceLocator.FindVoiceFile(
            roots,
            insp.Unit.FormKey,
            insp.Unit.SubrecordIndex,
            insp.Speaker?.VoiceType);

        if (match is null)
        {
            return new
            {
                found = false,
                searchedRootsCount = roots.Count,
                expectedHint = BuildExpectedVoiceHint(insp.Unit.FormKey, insp.Unit.SubrecordIndex, insp.Speaker?.VoiceType),
                voiceRoots = roots
            };
        }

        byte[] rawBytes = VoiceFileLocator.ReadVoiceBytes(match);
        if (!XwmaToWavTranscoder.TryDecodeToWav(rawBytes, out DecodedVoiceAudio? decoded, out string? error) || decoded is null)
        {
            return new
            {
                found = true,
                playable = false,
                error = error ?? "Audio decoding failed.",
                sourceKind = match.SourceKind,
                virtualPath = match.VirtualPath,
                archiveName = match.ArchiveName,
                originalFormat = match.Extension.TrimStart('.').ToUpperInvariant(),
                durationMs = FuzAudioReader.ReadDurationMs(rawBytes) ?? insp.Unit.FuzDurationMs ?? 0
            };
        }

        return BuildPlayableAudioDto(decoded, match.SourceKind, match.VirtualPath, match.ArchiveName);
    }

    private object PickAndDecodeManualVoiceFile()
    {
        string? filePath = RunFileDialog(false, "Bethesda & Standard Voice Audio (*.fuz;*.wav;*.xwm)|*.fuz;*.wav;*.xwm");
        if (string.IsNullOrEmpty(filePath))
            return new { cancelled = true };

        byte[] rawBytes = File.ReadAllBytes(filePath);
        if (!XwmaToWavTranscoder.TryDecodeToWav(rawBytes, out DecodedVoiceAudio? decoded, out string? error) || decoded is null)
            throw new InvalidDataException(error ?? "Unable to decode selected audio file.");

        return new
        {
            cancelled = false,
            audio = BuildPlayableAudioDto(decoded, "loose", Path.GetFileName(filePath), null)
        };
    }

    private object PickAndAddVoiceRoot()
    {
        string? picked = null;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Select Skyrim Data/ or Mod Voice Folder (contains sound\\voice\\ or .BSA archives)"
            };
            if (dlg.ShowDialog() == true)
                picked = dlg.FolderName;
        });

        if (string.IsNullOrWhiteSpace(picked))
            return new { cancelled = true };

        AppUserSettings current = AppSettingsStore.Load();
        List<string> nextRoots = [picked, .. (current.VoiceSearchRoots ?? [])];
        AppUserSettings saved = AppSettingsStore.Save(current with { VoiceSearchRoots = nextRoots });
        _voiceLocator.InvalidateCache();
        return new { cancelled = false, addedRoot = picked, voiceSearchRoots = saved.VoiceSearchRoots ?? [] };
    }

    private object GetVoiceRootsState(JsonElement p)
    {
        string branchSlug = GetString(p, "branchSlug");
        AppUserSettings settings = AppSettingsStore.Load();
        List<string> discovered = _store is not null && !string.IsNullOrWhiteSpace(branchSlug)
            ? CollectVoiceSearchRoots(_store, branchSlug)
            : (settings.VoiceSearchRoots ?? []).ToList();

        return new
        {
            configuredRoots = settings.VoiceSearchRoots ?? [],
            effectiveRoots = discovered
        };
    }

    private static List<string> CollectVoiceSearchRoots(LocProjStore store, string branchSlug)
    {
        List<string> roots = [];
        AppUserSettings settings = AppSettingsStore.Load();
        if (settings.VoiceSearchRoots is not null)
            roots.AddRange(settings.VoiceSearchRoots);

        try
        {
            foreach (var c in store.GetBranchContainerPaths(branchSlug))
            {
                if (!string.IsNullOrWhiteSpace(c.SourceFilePath))
                {
                    string? dir = Path.GetDirectoryName(c.SourceFilePath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        roots.Add(dir);
                }
            }
        }
        catch { /* ignore if branch not found */ }

        string? dbDir = Path.GetDirectoryName(store.DatabasePath);
        if (!string.IsNullOrEmpty(dbDir) && Directory.Exists(dbDir))
            roots.Add(dbDir);

        return roots
            .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static object BuildPlayableAudioDto(DecodedVoiceAudio decoded, string sourceKind, string virtualPath, string? archiveName) => new
    {
        found = true,
        playable = true,
        sourceKind,
        virtualPath,
        archiveName,
        originalFormat = decoded.Metadata.OriginalKind,
        hasLipSync = decoded.Metadata.HasLipData,
        durationMs = decoded.DurationMs,
        sampleRate = decoded.Metadata.SampleRate,
        channels = decoded.Metadata.Channels,
        decoderBackend = decoded.DecoderBackend,
        waveformPeaks = decoded.WaveformPeaks,
        audioDataUrl = $"data:audio/wav;base64,{Convert.ToBase64String(decoded.WavBytes)}"
    };

    private static string BuildExpectedVoiceHint(string formKey, int subIdx, string? voiceType)
    {
        int colon = formKey.IndexOf(':');
        if (colon <= 0) return string.Empty;
        string plugin = formKey[..colon];
        string hex8 = formKey[(colon + 1)..].PadLeft(8, '0');
        string voice = string.IsNullOrWhiteSpace(voiceType) ? "<VoiceType>" : voiceType;
        return $"sound\\voice\\{plugin}\\{voice}\\*_{hex8}_{Math.Max(1, subIdx + 1)}.fuz";
    }

    #endregion

    #region Inbound MCP Queue & Config Ergonomics

    private object SetMcpQueue(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branch = store.ResolveBranchSlug(GetString(p, "branchSlug"));
        bool queued = !p.TryGetProperty("queued", out var qEl) || qEl.GetBoolean();
        string? note = p.TryGetProperty("note", out var nEl) && nEl.ValueKind == JsonValueKind.String ? nEl.GetString() : null;
        List<long> ids = p.TryGetProperty("unitIds", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt64()).ToList()
            : [];

        (int updatedCount, int totalQueuedInBranch) = store.SetUnitsMcpQueue(branch, ids, queued, note);
        return new { branchSlug = branch, updatedCount, totalQueuedInBranch };
    }

    private object ClearMcpQueue(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branch = store.ResolveBranchSlug(GetString(p, "branchSlug"));
        int clearedCount = store.ClearMcpQueue(branch);
        return new { branchSlug = branch, clearedCount, totalQueuedInBranch = 0 };
    }

    private object GetLiveMcpSummary(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branch = store.ResolveBranchSlug(GetString(p, "branchSlug"));
        int queuedCount = store.GetQueuedMcpCount(branch);
        var snippet = BuildMcpServerSnippet();
        string antigravityPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".gemini", "config", "mcp_config.json");
        return new { branchSlug = branch, queuedCount, snippet, antigravityConfigPath = antigravityPath };
    }

    private object WriteAntigravityMcpConfig()
    {
        string dbPath = _store?.DatabasePath ?? throw new InvalidOperationException("Open a .locproj workspace first.");
        string selfExe = Environment.ProcessPath ?? string.Empty;
        string cliExe = !string.IsNullOrWhiteSpace(selfExe) && File.Exists(selfExe) &&
                        Path.GetFileName(selfExe).StartsWith("ModLocalizationWorkbench", StringComparison.OrdinalIgnoreCase)
            ? selfExe
            : Path.Combine(AppContext.BaseDirectory, "ModLocalizationWorkbench.exe");

        string configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "config");
        Directory.CreateDirectory(configDir);
        string configPath = Path.Combine(configDir, "mcp_config.json");

        JsonObject root = new();
        if (File.Exists(configPath))
        {
            File.Copy(configPath, configPath + ".bak", overwrite: true);
            string existing = File.ReadAllText(configPath);
            if (!string.IsNullOrWhiteSpace(existing))
                root = JsonNode.Parse(existing)?.AsObject() ?? new JsonObject();
        }

        if (root["mcpServers"] is not JsonObject servers)
        {
            servers = new JsonObject();
            root["mcpServers"] = servers;
        }

        servers["mod-localization-workbench"] = new JsonObject
        {
            ["command"] = cliExe,
            ["args"] = new JsonArray("mcp-serve", "--proj", dbPath)
        };

        File.WriteAllText(configPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return new { written = true, configPath, backupPath = File.Exists(configPath + ".bak") ? configPath + ".bak" : null };
    }

    #endregion
}
