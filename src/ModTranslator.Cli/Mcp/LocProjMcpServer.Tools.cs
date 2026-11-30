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
                limit = new { type = "integer" },
                offset = new { type = "integer" },
                onlyWithoutPendingCandidates = new { type = "boolean" },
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
        bool skipPending = args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("onlyWithoutPendingCandidates", out var spEl) || spEl.GetBoolean();
        List<string>? recordSigs = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("recordSigs", out var rsEl) && rsEl.ValueKind == JsonValueKind.Array
            ? rsEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : null;
        HashSet<string> excludeRecordSigs = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("excludeRecordSigs", out var exEl) && exEl.ValueKind == JsonValueKind.Array
            ? exEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : (recordSigs is { Count: > 0 } ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(["TES4"], StringComparer.OrdinalIgnoreCase));

        HitlState[] states = includeNeedsReview ? [HitlState.Untranslated, HitlState.NeedsReview] : [HitlState.Untranslated];
        UnitPageResult page = _store.QueryUnitsPage(new UnitQueryFilter(
            branch, offset, Math.Min(250, limit * 3), HitlStates: states, RecordSigs: recordSigs, ContainerPath: containerPath, SortField: "unitId"));

        List<(string RecSig, string SubSig, string SourceText)> batchRaw = [];
        List<object> batch = BuildEnrichedBatch(branch, page.Rows, limit, skipPending, excludeRecordSigs, questFormKey, out string corpus, batchRaw);
        IReadOnlyList<GlossaryTermDto> activeGlossary = DeterministicQaLinter.SliceMatchingTerms(corpus, _store.LoadAllGlossaryTerms());
        IReadOnlyList<SubSegmentTermHint> canonicalDictionaryTerms = _dictMatcher is not null
            ? _dictMatcher.ExtractCanonicalTermsForBatch(batchRaw)
            : [];
        return new { branchSlug = branch, totalMatched = page.TotalMatched, returned = batch.Count, activeGlossary, canonicalDictionaryTerms, units = batch };
    }

    private List<object> BuildEnrichedBatch(
        string branch,
        IReadOnlyList<TranslationUnitRowDto> rows,
        int limit,
        bool skipPending,
        HashSet<string> excludeRecordSigs,
        string? questFormKey,
        out string corpus,
        List<(string RecSig, string SubSig, string SourceText)> batchRaw)
    {
        List<object> batch = [];
        List<string> texts = [];
        foreach (TranslationUnitRowDto row in rows)
        {
            if (batch.Count >= limit) break;
            if (row.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked || row.DiffStatus == UpstreamDiffStatus.Removed) continue;
            if (excludeRecordSigs.Contains(row.RecordSig)) continue;
            if (questFormKey is not null && !string.Equals(row.QuestFormKey, questFormKey, StringComparison.OrdinalIgnoreCase)) continue;

            UnitContextInspectorDto ctx = _store.GetUnitInspector(branch, row.UnitId);
            if (skipPending && ctx.AiCandidates.Any(c => c.Status == "PENDING_REVIEW")) continue;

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
        if (batch.Count > 0)
            _store.InsertAiCandidatesAsGateway(jobId, branchId, AiProviderMappings.ToDbProviderKind(AiProviderKind.McpServer), modelId, batch.Count, 0, batch);

        return new { branchSlug = branch, jobId, candidatesStored = batch.Count, skippedProtected };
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
