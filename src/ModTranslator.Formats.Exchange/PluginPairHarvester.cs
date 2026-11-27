using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Domain.Models;

namespace ModTranslator.Formats.Exchange;

/// <summary>
/// Harvested source-to-target alignment pair extracted from real Bethesda plugins.
/// </summary>
public sealed record HarvestedPair(
    string StableUnitKey,
    string SourceText,
    string SourceHashSha256,
    string TargetText,
    string ContextSig);

/// <summary>
/// Aligns paired Bethesda plugins (<c>EN.esp</c> + <c>ES.esp</c>) or legacy translated plugins
/// against newer upstream plugins by canonical <c>FormKey + RecordSig + SubrecordSig + Index</c>.
/// </summary>
public static class PluginPairHarvester
{
    #region Alignment Helpers

    /// <summary>
    /// Harvests aligned translation pairs from an English source extraction and a translated plugin extraction.
    /// </summary>
    public static IReadOnlyList<HarvestedPair> HarvestPair(
        EspExtractionBundle sourceBundle,
        EspExtractionBundle translatedBundle)
    {
        Dictionary<string, ExtractedTranslationUnit> translatedByKey = translatedBundle.Units
            .GroupBy(u => u.StableUnitKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        List<HarvestedPair> pairs = [];
        foreach (ExtractedTranslationUnit src in sourceBundle.Units)
        {
            if (string.IsNullOrWhiteSpace(src.SourceText))
                continue;

            if (!translatedByKey.TryGetValue(src.StableUnitKey, out ExtractedTranslationUnit? dst))
                continue;

            if (string.IsNullOrWhiteSpace(dst.SourceText) || dst.SourceText == src.SourceText)
                continue;

            pairs.Add(new HarvestedPair(
                src.StableUnitKey,
                src.SourceText,
                src.SourceHashSha256,
                dst.SourceText,
                $"{src.RecordSig}:{src.SubrecordSig}"));
        }

        return pairs;
    }

    #endregion
}
