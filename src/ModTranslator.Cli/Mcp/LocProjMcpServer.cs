using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModTranslator.AiGateway;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;
using ModTranslator.Persistence.Sqlite;
using ModTranslator.Persistence.Sqlite.Dictionaries;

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
    private readonly IReadOnlyList<ActiveDictionaryRef> _activeDictionaries;
    private readonly StackedDictionaryMatcher? _dictMatcher;
    private readonly string _workspaceStatePath;

    public LocProjMcpServer(
        LocProjStore store,
        TextReader? input = null,
        TextWriter? output = null,
        IReadOnlyList<ActiveDictionaryRef>? activeDictionaries = null,
        string? workspaceStatePathOverride = null)
    {
        _store = store;
        _input = input ?? new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        _output = output ?? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        _activeDictionaries = activeDictionaries ?? DiscoverLocalDictionaries();
        if (_activeDictionaries.Count > 0)
            _dictMatcher = new StackedDictionaryMatcher(StackedDictionarySnapshot.Build(_activeDictionaries));
        _workspaceStatePath = AppDataPaths.ResolveWorkspaceStatePath(workspaceStatePathOverride);
    }

    private static IReadOnlyList<ActiveDictionaryRef> DiscoverLocalDictionaries()
    {
        string[] candidateDirs =
        [
            Path.Combine(AppContext.BaseDirectory, "dictionaries"),
            Path.Combine(Environment.CurrentDirectory, "dictionaries")
        ];

        List<ActiveDictionaryRef> list = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int priority = 1;
        foreach (string dir in candidateDirs.Where(Directory.Exists))
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.locdict", SearchOption.TopDirectoryOnly).OrderBy(Path.GetFileName))
            {
                string full = Path.GetFullPath(file);
                if (!seen.Add(full)) continue;
                list.Add(new ActiveDictionaryRef(Path.GetFileNameWithoutExtension(full), full, true, priority++));
            }
        }

        return list;
    }

    #region Main Loop & Protocol Router

    /// <summary>
    /// Reads newline-delimited (or Content-Length framed) JSON-RPC 2.0 MCP messages until EOF or cancellation.
    /// </summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? message = await ReadNextMessageAsync(ct);
            if (message is null) break;
            if (string.IsNullOrWhiteSpace(message)) continue;

            string? reply = HandleSingleMessage(message);
            if (reply is not null)
            {
                await _output.WriteLineAsync(reply.AsMemory(), ct);
                await _output.FlushAsync(ct);
            }
        }
    }

    private async Task<string?> ReadNextMessageAsync(CancellationToken ct)
    {
        string? firstLine = await _input.ReadLineAsync(ct);
        if (firstLine is null)
            return null;

        if (!firstLine.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            return firstLine;

        int contentLength = 0;
        if (int.TryParse(firstLine["Content-Length:".Length..].Trim(), out int parsed))
            contentLength = parsed;

        while (true)
        {
            string? header = await _input.ReadLineAsync(ct);
            if (header is null) return null;
            if (header.Length == 0) break;
            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(header["Content-Length:".Length..].Trim(), out int len))
            {
                contentLength = len;
            }
        }

        if (contentLength <= 0)
            return string.Empty;

        char[] buf = new char[contentLength];
        int readTotal = 0;
        while (readTotal < contentLength)
        {
            int n = await _input.ReadAsync(buf.AsMemory(readTotal, contentLength - readTotal), ct);
            if (n == 0) return null;
            readTotal += n;
        }

        return new string(buf);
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

    /// <summary>
    /// Returns the serialized MCP <c>tools/list</c> catalog for CLI inspection (<c>mcp-call --list-tools</c>).
    /// </summary>
    public static string GetToolCatalogJson() =>
        JsonSerializer.Serialize(new { tools = BuildToolCatalog() }, new JsonSerializerOptions(JsonOpts) { WriteIndented = true });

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
        serverInfo = new { name = "mod-localization-workbench", version = "1.3.0" }
    };

    private object ExecuteToolCall(JsonElement p)
    {
        string name = p.GetProperty("name").GetString() ?? string.Empty;
        JsonElement args = p.TryGetProperty("arguments", out var a) ? a : default;
        try
        {
            object payload = DispatchTool(name, args);
            return new
            {
                content = new[] { new { type = "text", text = JsonSerializer.Serialize(payload, JsonOpts) } },
                isError = false
            };
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidDataException or InvalidOperationException)
        {
            return new
            {
                content = new[] { new { type = "text", text = ex.Message } },
                isError = true
            };
        }
    }

    private object DispatchTool(string name, JsonElement args) => name switch
    {
        "get_project_summary" => _store.GetProjectSummary(),
        "get_active_selection" => RunGetActiveSelectionTool(args),
        "search_units" => RunSearchTool(args),
        "get_unit_context" => _store.GetUnitInspector(_store.ResolveBranchSlug(GetStr(args, "branchSlug")), GetRequiredLong(args, "unitId", "unit_id")),
        "get_batch_for_translation" or "get_untranslated_batch" => RunGetBatchTool(args),
        "list_glossary" => _store.LoadAllGlossaryTerms(),
        "validate_translation_qa" => RunValidateQaTool(args),
        "submit_translation_candidates" => RunSubmitCandidatesTool(args),
        "list_asset_tasks" => _store.LoadAssetTasks(_store.ResolveBranchSlug(GetStr(args, "branchSlug"))),
        "update_asset_task" => RunUpdateAssetTaskTool(args),
        "run_branch_qa" => RunBranchQaTool(args),
        "dictionary_list_active" => RunDictionaryListTool(),
        "dictionary_lookup_terms" => RunDictionaryLookupTool(args),
        _ => throw new InvalidOperationException($"Unknown MCP tool: {name}")
    };

    private static string GetStr(JsonElement el, string name, string fallback = "") =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    private static string GetStrAny(JsonElement el, string fallback, params string[] names)
    {
        if (el.ValueKind != JsonValueKind.Object) return fallback;
        foreach (string n in names)
        {
            if (el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
                return v.GetString() ?? fallback;
        }
        return fallback;
    }

    private static long GetRequiredLong(JsonElement el, params string[] names)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (string n in names)
            {
                if (el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long val))
                    return val;
            }
        }

        throw new ArgumentException($"Missing required integer argument: {string.Join(" / ", names)}");
    }

    private static string SerializeResponse(JsonElement idEl, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, result }, JsonOpts);

    private static string SerializeError(JsonElement idEl, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, error = new { code, message } }, JsonOpts);

    #endregion
}
