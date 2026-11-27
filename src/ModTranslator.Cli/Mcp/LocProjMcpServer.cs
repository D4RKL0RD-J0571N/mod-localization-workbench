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
public sealed class LocProjMcpServer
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
            if (line is null)
                break;

            if (string.IsNullOrWhiteSpace(line))
                continue;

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
                return null; // MCP notification (e.g. notifications/initialized)

            object result = RouteMethod(method, @params);
            return SerializeResponse(idEl.Value, result);
        }
        catch (Exception ex)
        {
            return idEl is null ? null : SerializeError(idEl.Value, -32000, ex.Message);
        }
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

    #region Initialize & Tool Definitions

    private static object BuildInitializeResult() => new
    {
        protocolVersion = "2024-11-05",
        capabilities = new { tools = new { listChanged = false } },
        serverInfo = new { name = "mod-localization-workbench", version = "1.1.0" }
    };

    private static object[] BuildToolCatalog() =>
    [
        ToolDef("get_project_summary", "Returns project metadata, branches, imported containers, and translation progress.",
            new { type = "object", properties = new { } }),
        ToolDef("search_units", "Queries translation units by smart/regex/exact search, HITL state, target status, or record type.",
            new
            {
                type = "object",
                required = new[] { "branchSlug" },
                properties = new
                {
                    branchSlug = new { type = "string" },
                    searchQuery = new { type = "string" },
                    searchMode = new { type = "string", @enum = new[] { "smart", "substring", "exact", "regex", "fts5" } },
                    hitlStates = new { type = "array", items = new { type = "string" } },
                    targetPresence = new { type = "string", @enum = new[] { "all", "empty", "translated", "identicalToSource", "hasPlaceholders" } },
                    limit = new { type = "integer" },
                    offset = new { type = "integer" }
                }
            }),
        ToolDef("get_unit_context", "Gets full speaker NPC, owning quest, dialogue topic thread, fuzzy TM, glossary hits, and QA report for one unit.",
            new
            {
                type = "object",
                required = new[] { "branchSlug", "unitId" },
                properties = new { branchSlug = new { type = "string" }, unitId = new { type = "integer" } }
            }),
        ToolDef("list_glossary", "Lists all terminology rules (preferred, do-not-translate, forbidden).",
            new { type = "object", properties = new { } }),
        ToolDef("validate_translation_qa", "Runs deterministic QA linter (placeholder parity, byte caps, glossary) on a proposed translation without saving.",
            new
            {
                type = "object",
                required = new[] { "branchSlug", "unitId", "candidateText" },
                properties = new
                {
                    branchSlug = new { type = "string" },
                    unitId = new { type = "integer" },
                    candidateText = new { type = "string" }
                }
            }),
        ToolDef("submit_translation_candidates", "Submits AI-suggested translations into ai_candidates for human review (never overwrites APPROVED/LOCKED units).",
            new
            {
                type = "object",
                required = new[] { "branchSlug", "modelId", "items" },
                properties = new
                {
                    branchSlug = new { type = "string" },
                    modelId = new { type = "string" },
                    items = new
                    {
                        type = "array",
                        items = new
                        {
                            type = "object",
                            required = new[] { "unit_id", "translated_text" },
                            properties = new
                            {
                                unit_id = new { type = "integer" },
                                translated_text = new { type = "string" },
                                notes = new { type = "string" }
                            }
                        }
                    }
                }
            })
    ];

    private static object ToolDef(string name, string description, object inputSchema) =>
        new { name, description, inputSchema };

    #endregion

    #region Tool Execution

    private object ExecuteToolCall(JsonElement p)
    {
        string name = p.GetProperty("name").GetString() ?? string.Empty;
        JsonElement args = p.TryGetProperty("arguments", out var a) ? a : default;

        object payload = name switch
        {
            "get_project_summary" => _store.GetProjectSummary(),
            "search_units" => RunSearchTool(args),
            "get_unit_context" => _store.GetUnitInspector(GetStr(args, "branchSlug"), args.GetProperty("unitId").GetInt64()),
            "list_glossary" => _store.LoadAllGlossaryTerms(),
            "validate_translation_qa" => RunValidateQaTool(args),
            "submit_translation_candidates" => RunSubmitCandidatesTool(args),
            _ => throw new InvalidOperationException($"Unknown MCP tool: {name}")
        };

        return new
        {
            content = new[] { new { type = "text", text = JsonSerializer.Serialize(payload, JsonOpts) } },
            isError = false
        };
    }

    private UnitPageResult RunSearchTool(JsonElement args)
    {
        UnitQueryFilter filter = JsonSerializer.Deserialize<UnitQueryFilter>(args.GetRawText(), JsonOpts)
            ?? throw new InvalidDataException("Invalid search_units arguments.");
        return _store.QueryUnitsPage(filter with { Limit = Math.Clamp(filter.Limit, 1, 100) });
    }

    private object RunValidateQaTool(JsonElement args)
    {
        string branch = GetStr(args, "branchSlug");
        long unitId = args.GetProperty("unitId").GetInt64();
        string candidate = GetStr(args, "candidateText");
        TranslationUnitRowDto u = _store.GetUnitInspector(branch, unitId).Unit;
        IReadOnlyList<QaIssue> issues = _qa.Validate(u.RecordSig, u.SubrecordSig, u.StringTableKind, u.PexSafetyTier, u.SourceText, candidate, u.FuzDurationMs, _store.LoadAllGlossaryTerms());
        return new { qaPassed = DeterministicQaLinter.GetMaxSeverity(issues) != QaSeverity.Error, issues };
    }

    private object RunSubmitCandidatesTool(JsonElement args)
    {
        string branch = GetStr(args, "branchSlug");
        string modelId = GetStr(args, "modelId", "mcp-agent");
        ProjectSummaryDto summary = _store.GetProjectSummary();
        long branchId = summary.Branches.First(b => b.BranchSlug == branch).BranchId;
        IReadOnlyList<GlossaryTermDto> glossary = _store.LoadAllGlossaryTerms();

        List<AiStructuredTranslationItem> submitted = ParseSubmittedItems(args);
        List<(long UnitId, string Text, string Notes, bool QaPassed, string QaJson, int InTok, int OutTok)> batch = [];
        int skippedProtected = 0;

        foreach (var item in submitted)
        {
            TranslationUnitRowDto u = _store.GetUnitInspector(branch, item.UnitId).Unit;
            if (u.HitlState is HitlState.Approved or HitlState.Locked || u.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            {
                skippedProtected++;
                continue;
            }

            IReadOnlyList<QaIssue> issues = _qa.Validate(u.RecordSig, u.SubrecordSig, u.StringTableKind, u.PexSafetyTier, u.SourceText, item.TranslatedText, u.FuzDurationMs, glossary);
            bool passed = DeterministicQaLinter.GetMaxSeverity(issues) != QaSeverity.Error;
            batch.Add((item.UnitId, item.TranslatedText, item.Notes ?? string.Empty, passed, JsonSerializer.Serialize(issues, JsonOpts), 0, item.TranslatedText.Length / 4));
        }

        string jobId = $"mcp-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        if (batch.Count > 0)
            _store.InsertAiCandidatesAsGateway(jobId, branchId, AiProviderMappings.ToDbProviderKind(AiProviderKind.McpServer), modelId, batch.Count, 0, batch);

        return new { jobId, candidatesStored = batch.Count, skippedProtected };
    }

    private static List<AiStructuredTranslationItem> ParseSubmittedItems(JsonElement args) =>
        args.TryGetProperty("items", out var arr)
            ? JsonSerializer.Deserialize<List<AiStructuredTranslationItem>>(arr.GetRawText(), JsonOpts) ?? []
            : [];

    private static string GetStr(JsonElement el, string name, string fallback = "") =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    private static string SerializeResponse(JsonElement idEl, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, result }, JsonOpts);

    private static string SerializeError(JsonElement idEl, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = idEl, error = new { code, message } }, JsonOpts);

    #endregion
}
