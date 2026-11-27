using System.Diagnostics;
using System.Text.Json;

namespace ModTranslator.AiGateway;

/// <summary>
/// Clean-room Model Context Protocol (MCP) JSON-RPC 2.0 <c>stdio</c> client
/// supporting capability discovery (<c>tools/list</c>) and batch translation calls (<c>tools/call</c>).
/// </summary>
public sealed class McpStdioClientProvider
{
    private static readonly TimeSpan RpcTimeout = TimeSpan.FromSeconds(60);

    #region Public Discovery & Inference Calls

    /// <summary>
    /// Connects to an MCP <c>stdio</c> server, initializes the session, and lists exposed tools.
    /// </summary>
    public async Task<IReadOnlyList<McpToolInfoDto>> ProbeToolsAsync(
        string command,
        IReadOnlyList<string>? args,
        CancellationToken ct)
    {
        using McpSession session = await OpenSessionAsync(command, args ?? [], ct);
        JsonElement toolsRes = await session.CallAsync("tools/list", new { }, ct);
        return ParseToolList(toolsRes);
    }

    /// <summary>
    /// Invokes a selected MCP translation tool over <c>stdio</c> and parses structured batch output.
    /// </summary>
    public async Task<AiProviderCallResult> TranslateBatchAsync(
        AiBatchRequest config,
        string systemPrompt,
        string userPrompt,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.McpCommand))
            throw new InvalidOperationException("MCP command is required for MCP client mode.");

        using McpSession session = await OpenSessionAsync(config.McpCommand, config.McpArgs ?? [], ct);
        IReadOnlyList<McpToolInfoDto> tools = ParseToolList(await session.CallAsync("tools/list", new { }, ct));
        string toolName = ResolveToolName(config.McpToolName, tools);

        object callArgs = BuildToolArguments(tools.FirstOrDefault(t => t.Name == toolName), config, systemPrompt, userPrompt);
        JsonElement res = await session.CallAsync("tools/call", new { name = toolName, arguments = callArgs }, ct);
        string rawText = ExtractTextFromToolResult(res);

        IReadOnlyList<AiStructuredTranslationItem> items = StructuredJsonExtractor.ExtractItems(rawText);
        return new AiProviderCallResult(items, (systemPrompt.Length + userPrompt.Length) / 4, Math.Max(1, rawText.Length / 4));
    }

    #endregion

    #region Session & Schema Helpers

    private static async Task<McpSession> OpenSessionAsync(string command, IReadOnlyList<string> args, CancellationToken ct)
    {
        McpSession session = new(command, args);
        await session.CallAsync("initialize", new
        {
            protocolVersion = "2024-11-05",
            capabilities = new { },
            clientInfo = new { name = "mod-localization-workbench", version = "1.1.0" }
        }, ct);
        await session.NotifyAsync("notifications/initialized", new { }, ct);
        return session;
    }

    private static List<McpToolInfoDto> ParseToolList(JsonElement toolsRes)
    {
        List<McpToolInfoDto> list = [];
        if (!toolsRes.TryGetProperty("tools", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            return list;

        foreach (JsonElement t in arr.EnumerateArray())
        {
            string name = t.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string desc = t.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            string schema = t.TryGetProperty("inputSchema", out var s) ? s.GetRawText() : "{}";
            if (!string.IsNullOrWhiteSpace(name))
                list.Add(new McpToolInfoDto(name, desc, schema));
        }

        return list;
    }

    private static string ResolveToolName(string? requested, IReadOnlyList<McpToolInfoDto> tools)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return requested.Trim();

        return tools.FirstOrDefault()?.Name
               ?? throw new InvalidOperationException("MCP server exposed zero callable tools.");
    }

    private static object BuildToolArguments(McpToolInfoDto? tool, AiBatchRequest cfg, string sysPrompt, string userPrompt)
    {
        string combined = $"{sysPrompt}\n\n{userPrompt}";
        if (tool is not null && tool.InputSchemaJson.Contains("units_json", StringComparison.OrdinalIgnoreCase))
        {
            return new
            {
                model_id = cfg.ModelId,
                source_locale = cfg.SourceLocale,
                target_locale = cfg.TargetLocale,
                system_prompt = sysPrompt,
                units_json = userPrompt
            };
        }

        return new { prompt = combined, model = cfg.ModelId };
    }

    private static string ExtractTextFromToolResult(JsonElement res)
    {
        if (res.TryGetProperty("isError", out var err) && err.ValueKind == JsonValueKind.True)
            throw new InvalidOperationException($"MCP tool reported error: {res.GetRawText()}");

        if (res.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in content.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                    return txt.GetString() ?? string.Empty;
            }
        }

        return res.GetRawText();
    }

    private sealed class McpSession : IDisposable
    {
        private readonly Process _proc;
        private int _nextId = 1;

        public McpSession(string command, IReadOnlyList<string> args)
        {
            ProcessStartInfo psi = ProcessLaunchHelper.CreateRedirectedStartInfo(command, args);
            _proc = Process.Start(psi) ?? throw new InvalidOperationException($"Cannot start MCP command: {command}");
        }

        public async Task NotifyAsync(string method, object @params, CancellationToken ct)
        {
            string line = JsonSerializer.Serialize(new { jsonrpc = "2.0", method, @params });
            await _proc.StandardInput.WriteLineAsync(line.AsMemory(), ct);
            await _proc.StandardInput.FlushAsync(ct);
        }

        public async Task<JsonElement> CallAsync(string method, object @params, CancellationToken ct)
        {
            int reqId = _nextId++;
            string line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = reqId, method, @params });
            await _proc.StandardInput.WriteLineAsync(line.AsMemory(), ct);
            await _proc.StandardInput.FlushAsync(ct);

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(RpcTimeout);

            while (true)
            {
                string? respLine = await _proc.StandardOutput.ReadLineAsync(timeout.Token)
                    ?? throw new EndOfStreamException("MCP server closed stdout unexpectedly.");
                if (string.IsNullOrWhiteSpace(respLine))
                    continue;

                using JsonDocument doc = JsonDocument.Parse(respLine);
                JsonElement root = doc.RootElement;
                if (!root.TryGetProperty("id", out var idEl) || idEl.GetInt32() != reqId)
                    continue;

                if (root.TryGetProperty("error", out var err))
                    throw new InvalidOperationException($"MCP JSON-RPC error: {err.GetRawText()}");

                return root.TryGetProperty("result", out var res) ? res.Clone() : default;
            }
        }

        public void Dispose()
        {
            try { if (!_proc.HasExited) _proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            _proc.Dispose();
        }
    }

    #endregion
}
