using System.Text;
using System.Text.Json;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;

namespace ModTranslator.AiGateway;

/// <summary>
/// Context-grouped, glossary-sliced, bounded-concurrency AI batch coordinator.
/// Produces validated <see cref="AiCandidateDto"/> records without mutating human-approved targets.
/// </summary>
public sealed class AiBatchCoordinator
{
    private readonly OpenAiCompatibleProvider _openAi = new();
    private readonly GeminiRestProvider _gemini = new();
    private readonly CliAgentProvider _cliAgent = new();
    private readonly McpStdioClientProvider _mcpClient = new();
    private readonly DeterministicQaLinter _qaLinter = new();

    #region Pre-Flight & Execution

    /// <summary>
    /// Computes deterministic token and batch estimates before running any AI inference.
    /// </summary>
    public static AiPreflightEstimate Estimate(
        IReadOnlyList<TranslationUnitRowDto> candidateUnits,
        int excludedProtectedCount,
        int excludedPexLockedCount,
        AiBatchRequest request)
    {
        int totalChars = candidateUnits.Sum(u => u.SourceText.Length);
        int batches = candidateUnits.Count == 0 ? 0 : (int)Math.Ceiling(candidateUnits.Count / (double)Math.Max(1, request.BatchSize));
        int estInTokens = (totalChars / 4) + (batches * 220);
        int estOutTokens = (int)Math.Ceiling(totalChars / 3.5) + (batches * 60);
        bool isLocal = request.ProviderKind is AiProviderKind.LmStudio or AiProviderKind.Ollama or AiProviderKind.CliAgent or AiProviderKind.McpClient ||
                       request.EndpointUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
                       request.EndpointUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase);

        decimal estCost = isLocal ? 0m : Math.Round((estInTokens * 0.0000005m) + (estOutTokens * 0.0000015m), 4);
        return new AiPreflightEstimate(
            candidateUnits.Count,
            excludedProtectedCount,
            excludedPexLockedCount,
            batches,
            estInTokens,
            estOutTokens,
            estCost,
            isLocal);
    }

    /// <summary>
    /// Groups units by Quest/Topic context, slices active glossary terms and optional N5→N6 canonical dictionary terms,
    /// executes batches via <c>Task.WhenEach</c>, and validates every candidate with <see cref="DeterministicQaLinter"/>.
    /// </summary>
    public async Task<IReadOnlyList<(AiStructuredTranslationItem Item, bool QaPassed, string QaJson, int InTok, int OutTok)>> RunBatchesAsync(
        string jobId,
        AiBatchRequest request,
        IReadOnlyList<TranslationUnitRowDto> units,
        IReadOnlyList<GlossaryTermDto> allGlossary,
        Action<AiBatchProgress>? onProgress,
        CancellationToken ct,
        Func<IReadOnlyList<TranslationUnitRowDto>, IReadOnlyList<SubSegmentTermHint>>? canonicalTermProvider = null)
    {
        List<List<TranslationUnitRowDto>> batches = BuildContextBatches(units, request.BatchSize);
        using SemaphoreSlim gate = new(Math.Max(1, request.MaxConcurrency));

        List<Task<(AiProviderCallResult Result, List<TranslationUnitRowDto> Batch)>> tasks = batches
            .Select(batch => ExecuteSingleBatchAsync(request, batch, allGlossary, canonicalTermProvider, gate, ct))
            .ToList();

        List<(AiStructuredTranslationItem, bool, string, int, int)> collected = [];
        int completed = 0;
        int qaFailed = 0;

        await foreach (var finished in Task.WhenEach(tasks).WithCancellation(ct))
        {
            (AiProviderCallResult res, List<TranslationUnitRowDto> batch) = await finished;
            completed++;
            ProcessBatchResult(res, batch, allGlossary, collected, ref qaFailed);
            onProgress?.Invoke(new AiBatchProgress(jobId, completed, batches.Count, collected.Count, qaFailed, "RUNNING"));
        }

        return collected;
    }

    #endregion

    #region Batching, Prompting, & Validation Helpers

    private static List<List<TranslationUnitRowDto>> BuildContextBatches(IReadOnlyList<TranslationUnitRowDto> units, int batchSize)
    {
        int size = Math.Clamp(batchSize, 1, 25);
        List<TranslationUnitRowDto> ordered = units
            .OrderBy(u => u.QuestFormKey ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(u => u.DialFormKey ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(u => u.UnitId)
            .ToList();

        List<List<TranslationUnitRowDto>> result = [];
        for (int i = 0; i < ordered.Count; i += size)
            result.Add(ordered.Skip(i).Take(size).ToList());

        return result;
    }

    private async Task<(AiProviderCallResult Result, List<TranslationUnitRowDto> Batch)> ExecuteSingleBatchAsync(
        AiBatchRequest config,
        List<TranslationUnitRowDto> batch,
        IReadOnlyList<GlossaryTermDto> allGlossary,
        Func<IReadOnlyList<TranslationUnitRowDto>, IReadOnlyList<SubSegmentTermHint>>? canonicalTermProvider,
        SemaphoreSlim gate,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            string corpus = string.Join('\n', batch.Select(u => u.SourceText));
            IReadOnlyList<GlossaryTermDto> slicedTerms = DeterministicQaLinter.SliceMatchingTerms(corpus, allGlossary);
            IReadOnlyList<SubSegmentTermHint> canonicalTerms = canonicalTermProvider is not null ? canonicalTermProvider(batch) : [];
            string sysPrompt = BuildSystemPrompt(config.SourceLocale, config.TargetLocale, slicedTerms, canonicalTerms);
            string userPrompt = BuildUserPrompt(batch);

            AiProviderCallResult res = config.ProviderKind switch
            {
                AiProviderKind.Gemini => await _gemini.TranslateBatchAsync(config, sysPrompt, userPrompt, ct),
                AiProviderKind.CliAgent => await _cliAgent.TranslateBatchAsync(config, sysPrompt, userPrompt, ct),
                AiProviderKind.McpClient => await _mcpClient.TranslateBatchAsync(config, sysPrompt, userPrompt, ct),
                _ => await _openAi.TranslateBatchAsync(config, sysPrompt, userPrompt, ct)
            };

            return (res, batch);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Builds the structured localization system prompt injecting project glossary rules first,
    /// followed by deduplicated high-confidence N5→N6 canonical game terminology from stacked <c>.locdict</c> stores.
    /// </summary>
    public static string BuildSystemPrompt(
        string srcLang,
        string dstLang,
        IReadOnlyList<GlossaryTermDto> terms,
        IReadOnlyList<SubSegmentTermHint>? canonicalTerms = null)
    {
        StringBuilder sb = new();
        sb.AppendLine($"You are an expert Skyrim SE mod localizer translating from {srcLang} to {dstLang}.");
        sb.AppendLine("Preserve ALL engine placeholders verbatim: <Alias=...>, <Global=...>, <mag>, <dur>, [pagebreak], %s, %d, \\n.");
        sb.AppendLine("Return JSON strictly matching: {\"translations\":[{\"unit_id\":123,\"translated_text\":\"...\",\"notes\":\"\"}]}.");
        HashSet<string> coveredTerms = new(StringComparer.OrdinalIgnoreCase);

        if (terms.Count > 0)
        {
            sb.AppendLine("Enforce these active project glossary terms (highest priority):");
            foreach (GlossaryTermDto t in terms)
            {
                coveredTerms.Add(t.SourceTerm);
                sb.AppendLine($"- {t.SourceTerm} => {t.TargetTerm} ({t.TermKind}, {t.GenderHint})");
            }
        }

        if (canonicalTerms is not null && canonicalTerms.Count > 0)
        {
            List<SubSegmentTermHint> filtered = canonicalTerms.Where(c => !coveredTerms.Contains(c.SourceTerm)).ToList();
            if (filtered.Count > 0)
            {
                sb.AppendLine("Canonical game terminology from stacked dictionaries (adapt grammatical gender/number naturally):");
                foreach (SubSegmentTermHint c in filtered)
                {
                    string dom = SemanticDomainMapper.ToDbValue(c.Domain);
                    sb.AppendLine($"- [{dom}] {c.SourceTerm} => {c.TargetTerm} ({c.ConfidencePct:F0}%, {c.SupportCount}x)");
                }
            }
        }

        return sb.ToString();
    }

    private static string BuildUserPrompt(List<TranslationUnitRowDto> batch)
    {
        var payload = batch.Select(u => new
        {
            unit_id = u.UnitId,
            record = $"{u.RecordSig}:{u.SubrecordSig}",
            quest = u.QuestFormKey ?? "",
            speaker = u.SpeakerFormKey ?? "",
            source_text = u.SourceText
        });
        return JsonSerializer.Serialize(payload);
    }

    private void ProcessBatchResult(
        AiProviderCallResult res,
        List<TranslationUnitRowDto> batch,
        IReadOnlyList<GlossaryTermDto> allGlossary,
        List<(AiStructuredTranslationItem, bool, string, int, int)> collected,
        ref int qaFailed)
    {
        Dictionary<long, TranslationUnitRowDto> lookup = batch.ToDictionary(u => u.UnitId);
        foreach (AiStructuredTranslationItem item in res.Items)
        {
            if (!lookup.TryGetValue(item.UnitId, out TranslationUnitRowDto? unit))
                continue;

            IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
                unit.RecordSig,
                unit.SubrecordSig,
                unit.StringTableKind,
                unit.PexSafetyTier,
                unit.SourceText,
                item.TranslatedText,
                unit.FuzDurationMs,
                allGlossary);

            bool passed = DeterministicQaLinter.GetMaxSeverity(issues) != QaSeverity.Error;
            if (!passed) qaFailed++;

            collected.Add((item, passed, JsonSerializer.Serialize(issues), res.InputTokens, res.OutputTokens));
        }
    }

    #endregion
}
