using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModTranslator.AiGateway;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Cli.Mcp;

/// <summary>
/// Built-in Model Context Protocol (MCP) JSON-RPC 2.0 <c>stdio</c> server for a <c>.locproj</c> database.
/// Allows external coding/AI agents to inspect context and submit guarded <c>ai_candidates</c>
/// while preserving SQLite <c>HITL_GUARD</c> immutability for <c>APPROVED</c> and <c>LOCKED</c> rows.
/// </summary>
public sealed partial class LocProjMcpServer
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly LocProjStore _store;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly DeterministicQaLinter _qa = new();

    public LocProjMcpServer(LocProjStore store, TextReader? input = null, TextWriter? output = null)
    {
        _store = store;
        _input = input ?? new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        _output = output ?? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    }

    #region Main Loop & Protocol Router

    /// <summary>
    /// Reads newline-delimited JSON-RPC 2.0 MCP messages until EOF or cancellation.
    /// </summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await _input.ReadLineAsync(ct);
            if (line is null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            string? reply = HandleSingleMessage(line);
            if (reply is not null)
                await _output.WriteLineAsync(reply.AsMemory(), ct);
        }
    }

    /// <summary>
    /// Processes a single JSON-RPC 2.0 request line and returns a serialized response, or <c>null</c> for notifications.
    /// </summary>
    public string? HandleSingleMessage(string rawJson)
    {
        JsonElement? idEl = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("id", out JsonElement idVal))
                idEl = idVal.Clone();

            string method = root.TryGetProperty("method", out var m) ? m.GetString() ?? string.Empty : string.Empty;
            JsonElement @params = root.TryGetProperty("params", out var p) ? p : default;
            if (idEl is null)
                return null;

            object result = RouteMethod(method, @params);
            return SerializeResponse(idEl.Value, result);
        }
        catch (Exception ex)
        {
            return idEl is null ? null : SerializeError(idEl.Value, -32000, ex.Message);
        }
    }

    /// <summary>
    /// Invokes a named MCP tool directly and returns the serialized JSON payload (used by CLI <c>mcp-call</c>).
    /// </summary>
    public string ExecuteToolDirectJson(string toolName, JsonElement args)
    {
        object payload = DispatchTool(toolName, args);
        return JsonSerializer.Serialize(payload, JsonOpts);
    }

    private object RouteMethod(string method, JsonElement p) => method switch
    {
        "initialize" => BuildInitializeResult(),
        "ping" => new { },
        "tools/list" => new { tools = BuildToolCatalog() },
        "tools/call" => ExecuteToolCall(p),
        _ => throw new InvalidOperationException($"Unsupported MCP method: {method}")
    };

    #endregion

    #region Initialize & Tool Execution

    private static object BuildInitializeResult() => new
    {
        protocolVersion = "2024-11-05",
        capabilities = new { tools = new { listChanged = false } },
        serverInfo = new { name = "mod-localization-workbench", version = "1.2.0" }
    };

    private object ExecuteToolCall(JsonElement p)
    {
        string name = p.GetProperty("name").GetString() ?? string.Empty;
        JsonElement args = p.TryGetProperty("arguments", out var a) ? a : default;
        object payload = DispatchTool(name, args);
        return new
        {
            content = new[] { new { type = "text", text = JsonSerializer.Serialize(payload, JsonOpts) } },
            isError = false
        };
    }

    private object DispatchTool(string name, JsonElement args) => name switch
    {
        "get_project_summary" => _store.GetProjectSummary(),
        "search_units" => RunSearchTool(args),
        "get_unit_context" => _store.GetUnitInspector(GetStr(args, "branchSlug"), args.GetProperty("unitId").GetInt64()),
        "get_batch_for_translation" => RunGetBatchTool(args),
        "list_glossary" => _store.LoadAllGlossaryTerms(),
        "validate_translation_qa" => RunValidateQaTool(args),
        "submit_translation_candidates" => RunSubmitCandidatesTool(args),
        "list_asset_tasks" => _store.LoadAssetTasks(GetStr(args, "branchSlug")),
        "update_asset_task" => RunUpdateAssetTaskTool(args),
        "run_branch_qa" => RunBranchQaTool(args),
        _ => throw new InvalidOperationException($"Unknown MCP tool: {name}")
    };

    private static string GetStr(JsonElement el, string name, string fallback = "") =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    private static string SerializeResponse(JsonElement idEl, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, result }, JsonOpts);

    private static string SerializeError(JsonElement idEl, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, error = new { code, message } }, JsonOpts);

    #endregion
}
