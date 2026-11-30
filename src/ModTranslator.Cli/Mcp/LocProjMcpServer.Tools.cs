using System.Text;
using System.Text.Json;
using ModTranslator.AiGateway;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Cli.Mcp;

public sealed partial class LocProjMcpServer
{
    #region Tool Catalog Definitions

    private static object[] BuildToolCatalog() =>
    [
        ToolDef("get_project_summary", "Returns project metadata, branches, imported containers, and translation progress.",
            new { type = "object", properties = new { } }),
        ToolDef("get_active_selection", "Reads the desktop Workbench's active tab, filters, and currently selected unitId (plus checkedUnitIds) from workspace.state.json, returning full unit context if selected.",
            new
            {
                type = "object",
                properties = new
                {
                    includeUnitContext = new { type = "boolean", description = "When true (default), includes full get_unit_context payload for selectedUnitId." },
                    includeNeighborUnits = new { type = "integer", description = "Optional count (0..10, default 0) of surrounding rows for extra context." }
                }
            }),
        BuildSearchUnitsToolDef(),
        ToolDef("get_unit_context", "Gets full speaker NPC, owning quest, dialogue topic thread, fuzzy TM, glossary hits, and QA report for one unit.",
            new { type = "object", required = new[] { "unitId" }, properties = new { branchSlug = new { type = "string" }, unitId = new { type = "integer" } } }),
        BuildBatchToolDef("get_untranslated_batch", "Fetches context-enriched untranslated units (with speaker, quest, dialogue thread, glossary hits, and N5 canonicalTerms) skipping TES4 metadata by default."),
        BuildBatchToolDef("get_batch_for_translation", "Alias of get_untranslated_batch: fetches context-enriched untranslated or review-needed units alongside active glossary and N5 dictionary terms."),
        ToolDef("list_glossary", "Lists all terminology rules (preferred, do-not-translate, forbidden).",
            new { type = "object", properties = new { } }),
        ToolDef("validate_translation_qa", "Runs deterministic QA linter on a proposed translation without saving.",
            new { type = "object", required = new[] { "unitId", "candidateText" }, properties = new { branchSlug = new { type = "string" }, unitId = new { type = "integer" }, candidateText = new { type = "string" } } }),
        BuildSubmitCandidatesToolDef(),
        ToolDef("list_asset_tasks", "Lists rasterized texture/asset localization QA tasks for a branch (defaults to primary branch).",
            new { type = "object", properties = new { branchSlug = new { type = "string" } } }),
        BuildUpdateAssetTaskToolDef(),
        ToolDef("run_branch_qa", "Runs deterministic QA across a branch and returns summary counts plus top findings.",
            new { type = "object", properties = new { branchSlug = new { type = "string" } } }),
        ToolDef("dictionary_list_active", "Lists active stacked .locdict community and base-game dictionaries loaded by the server.",
            new { type = "object", properties = new { } }),
        ToolDef("dictionary_lookup_terms", "Evaluates N1–N5 dictionary cascade and returns canonical N5 term chips with confidence/entropy for a source string.",
            new
            {
                type = "object",
                required = new[] { "sourceText" },
                properties = new
                {
                    sourceText = new { type = "string" },
                    recordSig = new { type = "string" },
                    subrecordSig = new { type = "string" },
                    formKey = new { type = "string" }
                }
            })
    ];

    private static object BuildSearchUnitsToolDef() => ToolDef(
        "search_units",
        "Queries translation units by search mode, HITL state, QA severity, record type, or target status (branchSlug defaults to primary branch).",
        new
        {
            type = "object",
            properties = new
            {
                branchSlug = new { type = "string" },
                containerPath = new { type = "string" },
                searchQuery = new { type = "string" },
                searchMode = new { type = "string", @enum = new[] { "smart", "substring", "exact", "regex", "fts5" } },
                searchScope = new { type = "string", @enum = new[] { "all", "source", "target", "identity", "notes" } },
                hitlStates = new { type = "array", items = new { type = "string" } },
                qaSeverities = new { type = "array", items = new { type = "string" } },
                recordSigs = new { type = "array", items = new { type = "string" } },
                pexSafetyTiers = new { type = "array", items = new { type = "string" } },
                targetPresence = new { type = "string", @enum = new[] { "all", "empty", "translated", "identicalToSource", "hasPlaceholders", "hasPendingCandidates" } },
                onlyQueuedForMcp = new { type = "boolean" },
                unitIds = new { type = "array", items = new { type = "integer" } },
                formKeys = new { type = "array", items = new { type = "string" } },
                limit = new { type = "integer" },
                offset = new { type = "integer" }
            }
        });

    private static object BuildBatchToolDef(string name, string description) => ToolDef(
        name,
        description,
        new
        {
            type = "object",
            properties = new
            {
                branchSlug = new { type = "string" },
                containerPath = new { type = "string" },
                questFormKey = new { type = "string" },
                recordSigs = new { type = "array", items = new { type = "string" } },
                excludeRecordSigs = new { type = "array", items = new { type = "string" } },
                unitIds = new { type = "array", items = new { type = "integer" } },
                formKeys = new { type = "array", items = new { type = "string" } },
                limit = new { type = "integer" },
                offset = new { type = "integer" },
                onlyWithoutPendingCandidates = new { type = "boolean" },
                onlyQueuedForMcp = new { type = "boolean" },
                includeNeedsReview = new { type = "boolean" }
            }
        });

    private static object BuildSubmitCandidatesToolDef() => ToolDef(
        "submit_translation_candidates",
        "Submits AI-suggested translations into ai_candidates for human review (never overwrites APPROVED/LOCKED units).",
        new
        {
            type = "object",
            required = new[] { "items" },
            properties = new
            {
                branchSlug = new { type = "string" },
                modelId = new { type = "string" },
                clearQueueFlag = new { type = "boolean", description = "When true (default), clears queued_for_mcp for each successfully staged unit." },
                items = new
                {
                    type = "array",
                    items = new
                    {
                        type = "object",
                        required = new[] { "unitId", "candidateText" },
                        properties = new
                        {
                            unitId = new { type = "integer" },
                            candidateText = new { type = "string" },
                            rationaleNote = new { type = "string" }
                        }
                    }
                }
            }
        });

    private static object BuildUpdateAssetTaskToolDef() => ToolDef(
        "update_asset_task",
        "Updates transcribed source text, approved target text, QA status, and notes for a rasterized asset task.",
        new
        {
            type = "object",
            required = new[] { "assetTaskId", "transcribedSourceText", "approvedTargetText", "qaStatus" },
            properties = new
            {
                branchSlug = new { type = "string" },
                assetTaskId = new { type = "integer" },
                transcribedSourceText = new { type = "string" },
                approvedTargetText = new { type = "string" },
                qaStatus = new { type = "string" },
                notes = new { type = "string" }
            }
        });

    private static object ToolDef(string name, string description, object inputSchema) =>
        new { name, description, inputSchema };

    #endregion

    #region Tool Handlers

    private object RunGetActiveSelectionTool(JsonElement args)
    {
        bool includeUnitContext = args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("includeUnitContext", out var icEl) || icEl.GetBoolean();
        int neighborCount = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("includeNeighborUnits", out var nbEl) && nbEl.TryGetInt32(out int nb)
            ? Math.Clamp(nb, 0, 10)
            : 0;

        string primaryBranch = _store.ResolveBranchSlug(null);
        int queuedMcpCount = _store.GetQueuedMcpCount(primaryBranch);

        if (!File.Exists(_workspaceStatePath))
            return new { found = false, stateFilePath = _workspaceStatePath, reason = "workspace.state.json does not exist yet.", queuedMcpCount };

        string? rawJson = ReadSharedFileWithRetry(_workspaceStatePath);
        if (string.IsNullOrWhiteSpace(rawJson))
            return new { found = false, stateFilePath = _workspaceStatePath, reason = "workspace.state.json is empty or unreadable.", queuedMcpCount };

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            var summary = _store.GetProjectSummary();
            string normProjPath = NormalizePathSafe(_store.DatabasePath);

            if (!root.TryGetProperty("projects", out JsonElement projectsEl) || projectsEl.ValueKind != JsonValueKind.Object)
                return new { found = false, stateFilePath = _workspaceStatePath, reason = "No projects recorded in workspace.state.json.", queuedMcpCount };

            JsonElement? matchedProject = null;
            string matchedProjectId = summary.ProjectId;
            string matchedBy = string.Empty;

            if (projectsEl.TryGetProperty(summary.ProjectId, out JsonElement byId))
            {
                matchedProject = byId;
                matchedBy = "projectId";
            }
            else
            {
                foreach (JsonProperty prop in projectsEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Object &&
                        prop.Value.TryGetProperty("lastKnownPath", out JsonElement lkpEl) &&
                        lkpEl.ValueKind == JsonValueKind.String &&
                        string.Equals(NormalizePathSafe(lkpEl.GetString()!), normProjPath, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedProject = prop.Value;
                        matchedProjectId = prop.Name;
                        matchedBy = "lastKnownPath";
                        break;
                    }
                }
            }

            if (matchedProject is null)
                return new { found = false, stateFilePath = _workspaceStatePath, reason = $"Project '{summary.ProjectId}' not found in workspace.state.json.", queuedMcpCount };

            JsonElement projEl = matchedProject.Value;
            string? lastActiveId = GetStr(root, "lastActiveProjectId");
            string? lastActivePath = GetStr(root, "lastActiveProjectPath");
            bool isProjectActiveInUi = string.Equals(lastActiveId, matchedProjectId, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(lastActivePath) && string.Equals(NormalizePathSafe(lastActivePath), normProjPath, StringComparison.OrdinalIgnoreCase));

            string activeTabId = GetStr(projEl, "activeTabId", "tab-all");
            JsonElement? activeTabEl = null;
            if (projEl.TryGetProperty("openTabs", out JsonElement tabsEl) && tabsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement t in tabsEl.EnumerateArray())
                {
                    activeTabEl ??= t;
                    if (string.Equals(GetStr(t, "tabId"), activeTabId, StringComparison.OrdinalIgnoreCase))
                    {
                        activeTabEl = t;
                        break;
                    }
                }
            }

            string tabBranch = activeTabEl is not null ? _store.ResolveBranchSlug(GetStr(activeTabEl.Value, "branchSlug")) : primaryBranch;
            queuedMcpCount = _store.GetQueuedMcpCount(tabBranch);
            long? selectedUnitId = activeTabEl is not null && activeTabEl.Value.TryGetProperty("selectedUnitId", out var suEl) && suEl.ValueKind == JsonValueKind.Number
                ? suEl.GetInt64()
                : null;
            List<long> checkedUnitIds = activeTabEl is not null && activeTabEl.Value.TryGetProperty("checkedUnitIds", out var cuEl) && cuEl.ValueKind == JsonValueKind.Array
                ? cuEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt64()).Take(500).ToList()
                : [];

            object? activeTabDto = activeTabEl is null ? null : new
            {
                tabId = GetStr(activeTabEl.Value, "tabId", "tab-all"),
                branchSlug = tabBranch,
                containerFilter = GetStr(activeTabEl.Value, "containerFilter"),
                searchQuery = GetStr(activeTabEl.Value, "searchQuery"),
                searchMode = GetStr(activeTabEl.Value, "searchMode", "smart"),
                searchScope = GetStr(activeTabEl.Value, "searchScope", "all"),
                hitlState = GetStr(activeTabEl.Value, "hitlState", "all"),
                sortField = GetStr(activeTabEl.Value, "sortField", "unitId"),
                sortDirection = GetStr(activeTabEl.Value, "sortDirection", "ASC"),
                pageOffset = activeTabEl.Value.TryGetProperty("pageOffset", out var poEl) && poEl.ValueKind == JsonValueKind.Number ? poEl.GetInt32() : 0,
                selectedUnitId,
                checkedUnitIds
            };

            UnitContextInspectorDto? selectedUnitContext = null;
            IReadOnlyList<TranslationUnitRowDto>? neighborUnits = null;
            if (selectedUnitId is > 0)
            {
                try
                {
                    if (includeUnitContext)
                        selectedUnitContext = _store.GetUnitInspector(tabBranch, selectedUnitId.Value);

                    if (neighborCount > 0)
                    {
                        List<long> ids = Enumerable.Range(-neighborCount, neighborCount * 2 + 1)
                            .Select(d => selectedUnitId.Value + d)
                            .Where(id => id > 0 && id != selectedUnitId.Value)
                            .ToList();
                        neighborUnits = _store.QueryUnitsPage(new UnitQueryFilter(tabBranch, 0, ids.Count, UnitIds: ids)).Rows;
                    }
                }
                catch { /* unit may belong to another branch or deleted container */ }
            }

            return new
            {
                found = true,
                stateFilePath = _workspaceStatePath,
                projectMatchedBy = matchedBy,
                projectId = matchedProjectId,
                isProjectActiveInUi,
                updatedAtUtc = GetStr(projEl, "updatedAtUtc"),
                activeTab = activeTabDto,
                selectedUnitContext,
                neighborUnits,
                queuedMcpCount
            };
        }
        catch (JsonException ex)
        {
            return new { found = false, stateFilePath = _workspaceStatePath, reason = $"Corrupt workspace.state.json: {ex.Message}", queuedMcpCount };
        }
    }

    private static string? ReadSharedFileWithRetry(string path)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader sr = new(fs, Encoding.UTF8);
                return sr.ReadToEnd();
            }
            catch (IOException) when (attempt == 0)
            {
                Thread.Sleep(25);
            }
            catch (IOException)
            {
                return null;
            }
        }
        return null;
    }

    private static string NormalizePathSafe(string raw)
    {
        try { return Path.GetFullPath(raw.Trim()); }
        catch { return raw.Trim(); }
    }

    private UnitPageResult RunSearchTool(JsonElement args)
    {
        UnitQueryFilter filter = args.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<UnitQueryFilter>(args.GetRawText(), JsonOpts) ?? new UnitQueryFilter(string.Empty)
            : new UnitQueryFilter(string.Empty);
        string branch = _store.ResolveBranchSlug(filter.BranchSlug);
        int limit = filter.Limit <= 0 ? 50 : Math.Clamp(filter.Limit, 1, 250);
        return _store.QueryUnitsPage(filter with { BranchSlug = branch, Limit = limit });
    }

    private object RunGetBatchTool(JsonElement args)
    {
        string branch = _store.ResolveBranchSlug(GetStr(args, "branchSlug"));
        string? containerPath = GetStr(args, "containerPath");
        if (string.IsNullOrWhiteSpace(containerPath)) containerPath = null;
        string? questFormKey = GetStr(args, "questFormKey");
        if (string.IsNullOrWhiteSpace(questFormKey)) questFormKey = null;

        int limit = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("limit", out var limEl) ? Math.Clamp(limEl.GetInt32(), 1, 100) : 30;
        int offset = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("offset", out var offEl) ? Math.Max(0, offEl.GetInt32()) : 0;
        bool includeNeedsReview = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("includeNeedsReview", out var nrEl) && nrEl.GetBoolean();
        bool onlyQueuedForMcp = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("onlyQueuedForMcp", out var qmEl) && qmEl.GetBoolean();
        bool skipPending = args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("onlyWithoutPendingCandidates", out var spEl) || spEl.GetBoolean();

        List<long>? unitIds = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("unitIds", out var uidEl) && uidEl.ValueKind == JsonValueKind.Array
            ? uidEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt64()).Distinct().Take(100).ToList()
            : null;
        if (unitIds is { Count: 0 }) unitIds = null;

        List<string>? formKeys = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("formKeys", out var fkEl) && fkEl.ValueKind == JsonValueKind.Array
            ? fkEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(100).ToList()
            : null;
        if (formKeys is { Count: 0 }) formKeys = null;

        List<string>? recordSigs = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("recordSigs", out var rsEl) && rsEl.ValueKind == JsonValueKind.Array
            ? rsEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : null;
        if (recordSigs is { Count: 0 }) recordSigs = null;

        HashSet<string> excludeRecordSigs = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("excludeRecordSigs", out var exEl) && exEl.ValueKind == JsonValueKind.Array
            ? exEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : (recordSigs is not null || unitIds is not null || formKeys is not null || onlyQueuedForMcp
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(["TES4"], StringComparer.OrdinalIgnoreCase));

        HitlState[]? states = (unitIds is not null || formKeys is not null || onlyQueuedForMcp)
            ? null
            : (includeNeedsReview ? [HitlState.Untranslated, HitlState.NeedsReview] : [HitlState.Untranslated]);

        UnitPageResult page = _store.QueryUnitsPage(new UnitQueryFilter(
            branch,
            offset,
            Math.Min(500, Math.Max(limit * 3, 150)),
            HitlStates: states,
            RecordSigs: recordSigs,
            ContainerPath: containerPath,
            SortField: "unitId",
            OnlyQueuedForMcp: onlyQueuedForMcp,
            UnitIds: unitIds,
            FormKeys: formKeys));

        List<TranslationUnitRowDto> filteredRows = page.Rows
            .Where(row =>
                row.PexSafetyTier != PexSafetyTier.Tier3StructuralLocked &&
                row.DiffStatus != UpstreamDiffStatus.Removed &&
                !excludeRecordSigs.Contains(row.RecordSig) &&
                (questFormKey is null || string.Equals(row.QuestFormKey, questFormKey, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        List<(string RecSig, string SubSig, string SourceText)> batchRaw = [];
        List<object> batch = BuildEnrichedBatch(branch, filteredRows, limit, skipPending, out string corpus, out int eligibleMatchedCount, batchRaw);
        IReadOnlyList<GlossaryTermDto> activeGlossary = DeterministicQaLinter.SliceMatchingTerms(corpus, _store.LoadAllGlossaryTerms());
        IReadOnlyList<SubSegmentTermHint> canonicalDictionaryTerms = _dictMatcher is not null
            ? _dictMatcher.ExtractCanonicalTermsForBatch(batchRaw)
            : [];
        int exactTotalMatched = filteredRows.Count < page.Rows.Count || skipPending
            ? eligibleMatchedCount
            : page.TotalMatched;
        return new { branchSlug = branch, totalMatched = exactTotalMatched, returned = batch.Count, activeGlossary, canonicalDictionaryTerms, units = batch };
    }

    private List<object> BuildEnrichedBatch(
        string branch,
        IReadOnlyList<TranslationUnitRowDto> rows,
        int limit,
        bool skipPending,
        out string corpus,
        out int eligibleMatchedCount,
        List<(string RecSig, string SubSig, string SourceText)> batchRaw)
    {
        List<object> batch = [];
        List<string> texts = [];
        eligibleMatchedCount = 0;

        foreach (TranslationUnitRowDto row in rows)
        {
            UnitContextInspectorDto ctx = _store.GetUnitInspector(branch, row.UnitId);
            if (skipPending && ctx.AiCandidates.Any(c => c.Status == "PENDING_REVIEW")) continue;

            eligibleMatchedCount++;
            if (batch.Count >= limit) continue;

            IReadOnlyList<SubSegmentTermHint> unitCanonicalTerms = _dictMatcher is not null
                ? _dictMatcher.EvaluateUnit(row.UnitId, row.FormKey, row.RecordSig, row.SubrecordSig, row.SourceText, DictionaryRigorConfig.Balanced).SubSegmentHints
                : [];

            texts.Add(row.SourceText);
            batchRaw.Add((row.RecordSig, row.SubrecordSig, row.SourceText));
            batch.Add(new
            {
                unitId = row.UnitId,
                record = $"{row.RecordSig}:{row.SubrecordSig}",
                edid = row.Edid,
                formKey = row.FormKey,
                containerPath = row.ContainerPath,
                pexSafetyTier = row.PexSafetyTier,
                sourceText = row.SourceText,
                currentTargetText = row.TargetText,
                queuedForMcp = row.QueuedForMcp,
                mcpQueueNote = row.McpQueueNote,
                mcpQueuedAtUtc = row.McpQueuedAtUtc,
                speakerName = ctx.Speaker?.DisplayName ?? ctx.Speaker?.Edid,
                speakerGender = ctx.Speaker?.Gender,
                questName = ctx.Quest?.DisplayName ?? ctx.Quest?.Edid,
                topicTitle = ctx.TopicTitle,
                callSiteNote = ctx.CallSiteNote,
                dialogueThread = ctx.DialogueThread,
                glossaryHits = ctx.GlossaryHits,
                canonicalTerms = unitCanonicalTerms
            });
        }

        corpus = string.Join('\n', texts);
        return batch;
    }

    private object RunValidateQaTool(JsonElement args)
    {
        string branch = _store.ResolveBranchSlug(GetStr(args, "branchSlug"));
        long unitId = GetRequiredLong(args, "unitId", "unit_id");
        string candidate = GetStrAny(args, string.Empty, "candidateText", "proposedTarget", "translatedText", "translated_text", "targetText", "target_text");
        TranslationUnitRowDto u = _store.GetUnitInspector(branch, unitId).Unit;
        IReadOnlyList<QaIssue> issues = _qa.Validate(u.RecordSig, u.SubrecordSig, u.StringTableKind, u.PexSafetyTier, u.SourceText, candidate, u.FuzDurationMs, _store.LoadAllGlossaryTerms());
        return new { qaPassed = DeterministicQaLinter.GetMaxSeverity(issues) != QaSeverity.Error, issues };
    }

    private object RunSubmitCandidatesTool(JsonElement args)
    {
        string branch = _store.ResolveBranchSlug(GetStr(args, "branchSlug"));
        string modelId = GetStrAny(args, "mcp-agent", "modelId", "model_id");
        long branchId = _store.GetProjectSummary().Branches.First(b => b.BranchSlug == branch).BranchId;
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
        bool clearQueue = args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("clearQueueFlag", out var cqEl) || cqEl.GetBoolean();
        if (batch.Count > 0)
            _store.InsertAiCandidatesAsGateway(jobId, branchId, AiProviderMappings.ToDbProviderKind(AiProviderKind.McpServer), modelId, batch.Count, 0, batch, clearMcpQueue: clearQueue);

        return new { branchSlug = branch, jobId, candidatesStored = batch.Count, skippedProtected, queuedMcpCount = _store.GetQueuedMcpCount(branch) };
    }

    private object RunUpdateAssetTaskTool(JsonElement args)
    {
        string branch = _store.ResolveBranchSlug(GetStr(args, "branchSlug"));
        long taskId = GetRequiredLong(args, "assetTaskId", "asset_task_id");
        _store.UpdateAssetTask(taskId, GetStr(args, "transcribedSourceText"), GetStr(args, "approvedTargetText"), GetStr(args, "qaStatus"), GetStr(args, "notes"));
        return _store.LoadAssetTasks(branch);
    }

    private object RunBranchQaTool(JsonElement args)
    {
        string branch = _store.ResolveBranchSlug(GetStr(args, "branchSlug"));
        (int checkedCount, int errors, int warnings) = _store.RunQaAcrossBranch(branch);
        UnitPageResult findings = _store.QueryUnitsPage(new UnitQueryFilter(branch, 0, 50, QaSeverities: [QaSeverity.Error, QaSeverity.Warn]));
        return new { branchSlug = branch, checkedCount, errors, warnings, topFindings = findings.Rows };
    }

    private object RunDictionaryListTool()
    {
        List<DictionaryMetadataDto> loaded = [];
        foreach (ActiveDictionaryRef d in _activeDictionaries.Where(x => x.Enabled && File.Exists(x.FilePath)))
        {
            using LocDictStore store = LocDictStore.OpenReadOnly(d.FilePath);
            loaded.Add(store.GetMetadata());
        }

        return new { count = loaded.Count, dictionaries = loaded };
    }

    private object RunDictionaryLookupTool(JsonElement args)
    {
        string sourceText = GetStr(args, "sourceText");
        string recSig = GetStr(args, "recordSig", "INFO");
        string subSig = GetStr(args, "subrecordSig", "NAM1");
        string formKey = GetStr(args, "formKey");
        if (_dictMatcher is null)
            return new { activeDictionaries = 0, match = (CascadeMatchResult?)null };

        CascadeMatchResult match = _dictMatcher.EvaluateUnit(0, formKey, recSig, subSig, sourceText, DictionaryRigorConfig.Balanced);
        return new { activeDictionaries = _activeDictionaries.Count, match };
    }

    private static List<AiStructuredTranslationItem> ParseSubmittedItems(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Missing arguments object for submit_translation_candidates.");

        JsonElement arr = default;
        bool found = (args.TryGetProperty("items", out arr) || args.TryGetProperty("candidates", out arr) || args.TryGetProperty("translations", out arr))
            && arr.ValueKind == JsonValueKind.Array;
        if (!found)
            throw new ArgumentException("Missing required array parameter 'items' (each item requires unitId and candidateText).");

        List<AiStructuredTranslationItem> parsed = [];
        int index = 0;
        foreach (JsonElement el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"items[{index}] must be a JSON object.");

            long unitId = 0;
            bool hasUnitId = (el.TryGetProperty("unitId", out var uEl) || el.TryGetProperty("unit_id", out uEl))
                && uEl.ValueKind == JsonValueKind.Number && uEl.TryGetInt64(out unitId) && unitId > 0;
            if (!hasUnitId)
                throw new ArgumentException($"items[{index}] is missing a valid positive integer 'unitId'.");

            string? candidateText = null;
            foreach (string key in new[] { "candidateText", "translatedText", "translated_text", "proposedTarget", "targetText", "target_text", "suggested_target" })
            {
                if (el.TryGetProperty(key, out var tEl) && tEl.ValueKind == JsonValueKind.String)
                {
                    candidateText = tEl.GetString();
                    break;
                }
            }

            if (candidateText is null)
                throw new ArgumentException($"items[{index}] (unitId={unitId}) is missing required string 'candidateText'.");

            string note = GetStrAny(el, string.Empty, "rationaleNote", "rationale_note", "rationale", "notes", "note");
            parsed.Add(new AiStructuredTranslationItem(unitId, candidateText, note));
            index++;
        }

        return parsed;
    }

    #endregion
}
