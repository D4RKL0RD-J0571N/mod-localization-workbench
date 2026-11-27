using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ModTranslator.AiGateway;

/// <summary>
/// Dynamically probes local AI runtimes (LM Studio, Ollama, OpenAI-compatible ports),
/// environment API keys, installed AI CLIs on <c>PATH</c>, and workspace <c>.mcp.json</c> configs.
/// </summary>
public sealed class AiConnectionDetector
{
    private static readonly HttpClient ProbeHttp = new() { Timeout = TimeSpan.FromMilliseconds(1400) };
    private readonly McpStdioClientProvider _mcpClient = new();

    #region Discovery & Live Connection Verification

    /// <summary>
    /// Scans local HTTP servers, environment API keys, PATH CLIs, and <c>.mcp.json</c> files in parallel.
    /// </summary>
    public async Task<IReadOnlyList<DetectedAiEndpointDto>> DetectAllAsync(string? workspaceDir, CancellationToken ct)
    {
        Task<DetectedAiEndpointDto> lmStudio = ProbeOpenAiModelsAsync("lmstudio-local", "LM Studio (localhost:1234)", AiProviderKind.LmStudio, "http://127.0.0.1:1234/v1", ct);
        Task<DetectedAiEndpointDto> ollamaHttp = ProbeOllamaTagsAsync(ct);
        Task<DetectedAiEndpointDto> llamaCpp = ProbeOpenAiModelsAsync("local-8080", "Local OpenAI-Compat (:8080)", AiProviderKind.OpenAiCompat, "http://127.0.0.1:8080/v1", ct);

        await Task.WhenAll(lmStudio, ollamaHttp, llamaCpp);

        List<DetectedAiEndpointDto> results = [lmStudio.Result, ollamaHttp.Result, llamaCpp.Result];
        results.AddRange(DetectEnvironmentCloudProviders());
        results.AddRange(DetectInstalledClis());
        results.AddRange(DetectWorkspaceMcpServers(workspaceDir));
        return results;
    }

    /// <summary>
    /// Tests a user-selected HTTP, CLI, or MCP connection configuration live before running a batch.
    /// </summary>
    public async Task<AiConnectionProbeResult> TestConnectionAsync(AiBatchRequest config, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            return config.ProviderKind switch
            {
                AiProviderKind.CliAgent => TestCliAgent(config, sw),
                AiProviderKind.McpClient => await TestMcpClientAsync(config, sw, ct),
                AiProviderKind.Ollama => await TestOllamaAsync(config, sw, ct),
                AiProviderKind.Gemini => TestGeminiKeyPresence(config, sw),
                _ => await TestOpenAiCompatAsync(config, sw, ct)
            };
        }
        catch (Exception ex)
        {
            return new AiConnectionProbeResult(false, ex.Message, [], [], (int)sw.ElapsedMilliseconds);
        }
    }

    #endregion

    #region HTTP, CLI, & MCP Probing Helpers

    private static async Task<DetectedAiEndpointDto> ProbeOpenAiModelsAsync(string id, string label, AiProviderKind kind, string baseUrl, CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            using HttpResponseMessage res = await ProbeHttp.GetAsync($"{baseUrl.TrimEnd('/')}/models", ct);
            if (!res.IsSuccessStatusCode)
                return OfflineEndpoint(id, label, kind, baseUrl, $"HTTP {(int)res.StatusCode}");

            List<string> models = ParseOpenAiModelList(await res.Content.ReadAsStringAsync(ct));
            return new DetectedAiEndpointDto(id, label, kind, baseUrl, string.Empty, models, true, false, (int)sw.ElapsedMilliseconds, $"{models.Count} model(s) loaded");
        }
        catch
        {
            return OfflineEndpoint(id, label, kind, baseUrl, "Port not listening");
        }
    }

    private static async Task<DetectedAiEndpointDto> ProbeOllamaTagsAsync(CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        const string baseUrl = "http://127.0.0.1:11434/v1";
        try
        {
            using HttpResponseMessage res = await ProbeHttp.GetAsync("http://127.0.0.1:11434/api/tags", ct);
            if (!res.IsSuccessStatusCode)
                return OfflineEndpoint("ollama-local", "Ollama HTTP (localhost:11434)", AiProviderKind.Ollama, baseUrl, $"HTTP {(int)res.StatusCode}");

            List<string> models = ParseOllamaTagList(await res.Content.ReadAsStringAsync(ct));
            return new DetectedAiEndpointDto("ollama-local", "Ollama HTTP (localhost:11434)", AiProviderKind.Ollama, baseUrl, string.Empty, models, true, false, (int)sw.ElapsedMilliseconds, $"{models.Count} local model(s)");
        }
        catch
        {
            return OfflineEndpoint("ollama-local", "Ollama HTTP (localhost:11434)", AiProviderKind.Ollama, baseUrl, "Port not listening");
        }
    }

    private static IReadOnlyList<DetectedAiEndpointDto> DetectEnvironmentCloudProviders()
    {
        bool hasGemini = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY")) ||
                         !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOOGLE_API_KEY"));
        bool hasOpenAi = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"));

        return
        [
            new DetectedAiEndpointDto("gemini-env", "Google Gemini API", AiProviderKind.Gemini, "https://generativelanguage.googleapis.com/v1beta", string.Empty,
                ["gemini-2.5-flash", "gemini-2.5-pro"], hasGemini, hasGemini, 0, hasGemini ? "GEMINI_API_KEY detected" : "Set GEMINI_API_KEY or paste key"),
            new DetectedAiEndpointDto("openai-env", "OpenAI API", AiProviderKind.OpenAiCompat, "https://api.openai.com/v1", string.Empty,
                ["gpt-4o-mini", "gpt-4.1-mini"], hasOpenAi, hasOpenAi, 0, hasOpenAi ? "OPENAI_API_KEY detected" : "Set OPENAI_API_KEY or paste key")
        ];
    }

    private static IReadOnlyList<DetectedAiEndpointDto> DetectInstalledClis()
    {
        (string Id, string Cmd, string Label, string Args, string[] Models)[] known =
        [
            ("cli-ollama", "ollama", "CLI: ollama run", "run {model}", ["qwen2.5:14b", "llama3.1:8b"]),
            ("cli-gemini", "gemini", "CLI: gemini", "-m {model}", ["gemini-2.5-flash"]),
            ("cli-claude", "claude", "CLI: claude -p", "-p --output-format text", ["claude-sonnet"]),
            ("cli-codex", "codex", "CLI: codex exec", "exec -", ["codex-default"]),
            ("cli-llm", "llm", "CLI: llm (SimonW)", "-m {model}", ["default"])
        ];

        List<DetectedAiEndpointDto> found = [];
        foreach (var item in known)
        {
            string? exe = ProcessLaunchHelper.ResolveExecutableOnPath(item.Cmd);
            if (exe is not null)
                found.Add(new DetectedAiEndpointDto(item.Id, item.Label, AiProviderKind.CliAgent, exe, item.Args, item.Models, true, false, 0, "Detected on PATH"));
        }

        return found;
    }

    private static IReadOnlyList<DetectedAiEndpointDto> DetectWorkspaceMcpServers(string? workspaceDir)
    {
        if (string.IsNullOrWhiteSpace(workspaceDir))
            return [];

        string mcpPath = Path.Combine(workspaceDir, ".mcp.json");
        if (!File.Exists(mcpPath))
            return [];

        List<DetectedAiEndpointDto> found = [];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(mcpPath));
            if (!doc.RootElement.TryGetProperty("mcpServers", out var servers) || servers.ValueKind != JsonValueKind.Object)
                return found;

            foreach (JsonProperty prop in servers.EnumerateObject())
            {
                string cmd = prop.Value.TryGetProperty("command", out var c) ? c.GetString() ?? "" : "";
                string args = prop.Value.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                    ? string.Join(" ", a.EnumerateArray().Select(x => x.GetString()))
                    : string.Empty;
                if (!string.IsNullOrWhiteSpace(cmd))
                    found.Add(new DetectedAiEndpointDto($"mcp-{prop.Name}", $"MCP Server: {prop.Name}", AiProviderKind.McpClient, cmd, args, [], true, false, 0, "Loaded from .mcp.json"));
            }
        }
        catch { /* ignore malformed user .mcp.json */ }

        return found;
    }

    private static AiConnectionProbeResult TestCliAgent(AiBatchRequest config, Stopwatch sw)
    {
        string cmd = string.IsNullOrWhiteSpace(config.CliCommand) ? "ollama" : config.CliCommand;
        string? resolved = ProcessLaunchHelper.ResolveExecutableOnPath(cmd);
        return resolved is null
            ? new AiConnectionProbeResult(false, $"Executable '{cmd}' not found on PATH.", [], [], (int)sw.ElapsedMilliseconds)
            : new AiConnectionProbeResult(true, $"CLI executable resolved: {resolved}", [], [], (int)sw.ElapsedMilliseconds);
    }

    private async Task<AiConnectionProbeResult> TestMcpClientAsync(AiBatchRequest config, Stopwatch sw, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.McpCommand))
            return new AiConnectionProbeResult(false, "Enter an MCP server command first.", [], [], (int)sw.ElapsedMilliseconds);

        IReadOnlyList<McpToolInfoDto> tools = await _mcpClient.ProbeToolsAsync(config.McpCommand, config.McpArgs, ct);
        return new AiConnectionProbeResult(true, $"MCP connected: {tools.Count} tool(s) available.", [], tools, (int)sw.ElapsedMilliseconds);
    }

    private static async Task<AiConnectionProbeResult> TestOllamaAsync(AiBatchRequest config, Stopwatch sw, CancellationToken ct)
    {
        Uri baseUri = new(config.EndpointUrl.TrimEnd('/'));
        string tagsUrl = $"{baseUri.Scheme}://{baseUri.Authority}/api/tags";
        using HttpResponseMessage res = await ProbeHttp.GetAsync(tagsUrl, ct);
        string raw = await res.Content.ReadAsStringAsync(ct);
        List<string> models = res.IsSuccessStatusCode ? ParseOllamaTagList(raw) : [];
        return new AiConnectionProbeResult(res.IsSuccessStatusCode, res.IsSuccessStatusCode ? $"Ollama online ({models.Count} models)" : $"HTTP {(int)res.StatusCode}", models, [], (int)sw.ElapsedMilliseconds);
    }

    private static AiConnectionProbeResult TestGeminiKeyPresence(AiBatchRequest config, Stopwatch sw)
    {
        bool ok = !string.IsNullOrWhiteSpace(config.ApiKey) ||
                  !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEMINI_API_KEY")) ||
                  !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GOOGLE_API_KEY"));
        return new AiConnectionProbeResult(ok, ok ? "Gemini key configured (local UI or GEMINI_API_KEY)." : "Missing Gemini API key.", ["gemini-2.5-flash", "gemini-2.5-pro"], [], (int)sw.ElapsedMilliseconds);
    }

    private static async Task<AiConnectionProbeResult> TestOpenAiCompatAsync(AiBatchRequest config, Stopwatch sw, CancellationToken ct)
    {
        using HttpRequestMessage req = new(HttpMethod.Get, $"{config.EndpointUrl.TrimEnd('/')}/models");
        string? key = !string.IsNullOrWhiteSpace(config.ApiKey) ? config.ApiKey : Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(key))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        using HttpResponseMessage res = await ProbeHttp.SendAsync(req, ct);
        string raw = await res.Content.ReadAsStringAsync(ct);
        List<string> models = res.IsSuccessStatusCode ? ParseOpenAiModelList(raw) : [];
        return new AiConnectionProbeResult(res.IsSuccessStatusCode, res.IsSuccessStatusCode ? $"Endpoint online ({models.Count} models)" : $"HTTP {(int)res.StatusCode}", models, [], (int)sw.ElapsedMilliseconds);
    }

    private static List<string> ParseOpenAiModelList(string json)
    {
        List<string> list = [];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in data.EnumerateArray())
                    if (m.TryGetProperty("id", out var idEl) && idEl.GetString() is string s) list.Add(s);
            }
        }
        catch { /* ignore parse errors */ }
        return list;
    }

    private static List<string> ParseOllamaTagList(string json)
    {
        List<string> list = [];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("models", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in data.EnumerateArray())
                    if (m.TryGetProperty("name", out var nEl) && nEl.GetString() is string s) list.Add(s);
            }
        }
        catch { /* ignore parse errors */ }
        return list;
    }

    private static DetectedAiEndpointDto OfflineEndpoint(string id, string label, AiProviderKind kind, string endpoint, string note) =>
        new(id, label, kind, endpoint, string.Empty, [], false, false, 0, note);

    #endregion
}
