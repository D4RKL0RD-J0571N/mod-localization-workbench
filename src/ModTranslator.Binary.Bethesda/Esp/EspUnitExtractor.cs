using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Strings;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Full extraction bundle emitted from an <see cref="EspPluginDocument"/>.
/// </summary>
public sealed record EspExtractionBundle(
    EspPluginDocument Document,
    IReadOnlyList<ExtractedTranslationUnit> Units,
    IReadOnlyList<ContextEntity> Entities,
    IReadOnlyList<ContextEdge> Edges);

/// <summary>
/// Clean-room extractor converting parsed <see cref="EspPluginDocument"/> trees into
/// translation units and a normalized relational context graph.
/// </summary>
public static class EspUnitExtractor
{
    #region Public Extraction API

    /// <summary>
    /// Extracts all translatable units and relational context nodes/edges from a plugin document.
    /// </summary>
    public static EspExtractionBundle Extract(
        EspPluginDocument doc,
        SubrecordRegistry registry,
        StringsLookupSet? externalStrings = null,
        IReadOnlyDictionary<string, int>? fuzDurationsByVoiceAndForm = null)
    {
        ContextGraphBuilder graph = new(doc.Masters, doc.FileName);
        List<ExtractedTranslationUnit> units = [];

        ExtractTes4HeaderUnits(doc, registry, units);
        WalkNodes(doc.TopNodes, doc, registry, externalStrings, graph, units, currentDialFormKey: null);

        Dictionary<string, (string? Speaker, string? Quest, string? Dial)> infoLinks = graph.BuildInfoLinkIndex();
        List<ExtractedTranslationUnit> enriched = EnrichUnits(units, infoLinks, fuzDurationsByVoiceAndForm);

        return new EspExtractionBundle(doc, enriched, graph.Entities, graph.Edges);
    }

    #endregion

    #region Node & Record Walkers

    private static void ExtractTes4HeaderUnits(EspPluginDocument doc, SubrecordRegistry registry, List<ExtractedTranslationUnit> units)
    {
        string tes4Key = $"{doc.FileName}:000000";
        Dictionary<string, int> idxMap = new(StringComparer.Ordinal);
        foreach (EspSubrecordSlice sub in EspTlvReader.ParseSubrecords(doc.Tes4Header.RawPayload))
        {
            if (sub.Signature is not ("CNAM" or "SNAM"))
                continue;

            int idx = idxMap.GetValueOrDefault(sub.Signature);
            idxMap[sub.Signature] = idx + 1;
            string text = DecodeNullTerminated(sub.Payload.Span, registry.PrimaryEncoding, registry.FallbackEncoding);
            if (!string.IsNullOrEmpty(text))
            {
                units.Add(CreateUnit(tes4Key, "TES4", "TES4", sub.Signature, idx, StringTableKind.None, null, text, null));
            }
        }
    }

    private static void WalkNodes(
        IReadOnlyList<EspTreeNode> nodes,
        EspPluginDocument doc,
        SubrecordRegistry registry,
        StringsLookupSet? externalStrings,
        ContextGraphBuilder graph,
        List<ExtractedTranslationUnit> units,
        string? currentDialFormKey)
    {
        string? activeDialKey = currentDialFormKey;
        foreach (EspTreeNode node in nodes)
        {
            if (node is EspGroupNode group)
            {
                string? childDial = group.GroupType == 7
                    ? FormKey.FromRawFormId(group.LabelAsFormId(), doc.Masters, doc.FileName).ToString()
                    : activeDialKey;
                WalkNodes(group.Children, doc, registry, externalStrings, graph, units, childDial);
            }
            else if (node is EspRecordNode rec)
            {
                string fk = FormKey.FromRawFormId(rec.RawFormId, doc.Masters, doc.FileName).ToString();
                if (rec.Signature == "DIAL")
                    activeDialKey = fk;

                ExtractRecord(rec, fk, doc, registry, externalStrings, graph, units, rec.Signature == "INFO" ? activeDialKey : null);
            }
        }
    }

    private static void ExtractRecord(
        EspRecordNode rec,
        string formKey,
        EspPluginDocument doc,
        SubrecordRegistry registry,
        StringsLookupSet? externalStrings,
        ContextGraphBuilder graph,
        List<ExtractedTranslationUnit> units,
        string? parentDialFormKey)
    {
        ReadOnlyMemory<byte> payload = EspTlvReader.GetDecompressedPayload(rec);
        List<EspSubrecordSlice> subs = EspTlvReader.ParseSubrecords(payload.Span);

        string edid = ExtractEdid(subs, registry);
        string? fullName = null;
        byte? lastEpft = null;
        Dictionary<string, int> subCounts = new(StringComparer.Ordinal);

        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.Signature == "EPFT" && sub.PayloadLength >= 1)
                lastEpft = sub.Payload.Span[0];

            if (sub.Signature == "VMAD")
                ExtractVmadStrings(rec.Signature, formKey, edid, sub.Payload.Span, registry, units);

            if (registry.TryMatchTextSubrecord(rec.Signature, sub.Signature, edid, lastEpft, out StringTableKind tableKind, out _))
            {
                int idx = subCounts.GetValueOrDefault(sub.Signature);
                subCounts[sub.Signature] = idx + 1;
                (string text, uint? strId, StringTableKind effectiveKind) = ResolveSubrecordText(
                    doc.Tes4Header.IsLocalized, tableKind, sub.Payload.Span, externalStrings, registry);

                if (sub.Signature == "FULL" && fullName is null)
                    fullName = text;

                if (!string.IsNullOrEmpty(text))
                    units.Add(CreateUnit(formKey, rec.Signature, edid, sub.Signature, idx, effectiveKind, strId, text, parentDialFormKey));
            }
        }

        graph.InspectRecord(rec.Signature, formKey, edid, fullName ?? string.Empty, subs, registry, parentDialFormKey);
    }

    private static void ExtractVmadStrings(
        string recSig,
        string formKey,
        string edid,
        ReadOnlySpan<byte> vmadPayload,
        SubrecordRegistry registry,
        List<ExtractedTranslationUnit> units)
    {
        foreach (VmadStringEntry entry in VmadCodec.ExtractStrings(vmadPayload, registry.PrimaryEncoding, registry.FallbackEncoding))
        {
            if (string.IsNullOrWhiteSpace(entry.Text))
                continue;

            string stableKey = $"{formKey}|VMAD|{entry.ScriptName}.{entry.PropertyName}|{entry.ArrayIndex}";
            string hash = ComputeSha256(entry.Text);
            units.Add(new ExtractedTranslationUnit(
                stableKey,
                formKey,
                recSig,
                edid,
                $"VMAD:{entry.PropertyName}",
                entry.ArrayIndex,
                StringTableKind.Vmad,
                null,
                null,
                PexSafetyTier.Na,
                entry.Text,
                hash,
                null,
                null,
                null,
                null,
                entry.ScriptName));
        }
    }

    #endregion

    #region Decoding & Enrichment Helpers

    private static (string Text, uint? StringId, StringTableKind Kind) ResolveSubrecordText(
        bool isLocalized,
        StringTableKind expectedKind,
        ReadOnlySpan<byte> span,
        StringsLookupSet? externalStrings,
        SubrecordRegistry registry)
    {
        if (isLocalized && span.Length == 4)
        {
            uint strId = BinaryPrimitives.ReadUInt32LittleEndian(span);
            if (strId == 0)
                return (string.Empty, 0, expectedKind);

            string resolved = externalStrings?.Resolve(expectedKind, strId) ?? $"<StringNotFound:{strId:X6}>";
            return (resolved, strId, expectedKind);
        }

        string text = DecodeNullTerminated(span, registry.PrimaryEncoding, registry.FallbackEncoding);
        return (text, null, StringTableKind.None);
    }

    private static string ExtractEdid(List<EspSubrecordSlice> subs, SubrecordRegistry registry)
    {
        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.Signature == "EDID")
                return DecodeNullTerminated(sub.Payload.Span, registry.PrimaryEncoding, registry.FallbackEncoding);
        }

        return string.Empty;
    }

    private static string DecodeNullTerminated(ReadOnlySpan<byte> span, Encoding primary, Encoding fallback)
    {
        int trimLen = span.IndexOf((byte)0);
        ReadOnlySpan<byte> slice = trimLen >= 0 ? span[..trimLen] : span;
        try { return primary.GetString(slice); }
        catch (DecoderFallbackException) { return fallback.GetString(slice); }
    }

    private static ExtractedTranslationUnit CreateUnit(
        string formKey,
        string recordSig,
        string edid,
        string subSig,
        int subIndex,
        StringTableKind kind,
        uint? strId,
        string text,
        string? dialKey)
    {
        string stableKey = $"{formKey}|{recordSig}|{subSig}|{subIndex}";
        return new ExtractedTranslationUnit(
            stableKey,
            formKey,
            recordSig,
            edid,
            subSig,
            subIndex,
            kind,
            strId,
            null,
            PexSafetyTier.Na,
            text,
            ComputeSha256(text),
            null,
            null,
            dialKey,
            null);
    }

    private static List<ExtractedTranslationUnit> EnrichUnits(
        List<ExtractedTranslationUnit> units,
        Dictionary<string, (string? Speaker, string? Quest, string? Dial)> infoLinks,
        IReadOnlyDictionary<string, int>? fuzDurations)
    {
        List<ExtractedTranslationUnit> result = new(units.Count);
        foreach (ExtractedTranslationUnit unit in units)
        {
            string? speaker = null;
            string? quest = null;
            string? dial = unit.DialFormKey;

            if (infoLinks.TryGetValue(unit.FormKey, out var link))
            {
                speaker = link.Speaker;
                quest = link.Quest;
                dial ??= link.Dial;
            }

            int? fuzMs = fuzDurations is not null && fuzDurations.TryGetValue(unit.FormKey, out int dur) ? dur : null;
            result.Add(unit with
            {
                SpeakerFormKey = speaker,
                QuestFormKey = quest,
                DialFormKey = dial,
                FuzDurationMs = fuzMs
            });
        }

        return result;
    }

    /// <summary>
    /// Computes lowercase hex SHA-256 of UTF-8 source text for immutable diff detection.
    /// </summary>
    public static string ComputeSha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    #endregion
}
