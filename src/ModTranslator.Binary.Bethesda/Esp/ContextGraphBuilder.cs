using System.Buffers.Binary;
using System.Text.Json;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Esp;

/// <summary>
/// Resolves relational Bethesda context entities (<c>NPC_</c>, <c>VTYP</c>, <c>RACE</c>, <c>QUST</c>, <c>DIAL</c>, <c>INFO</c>, <c>MGEF</c>)
/// and pointer edges directly from subrecord payloads.
/// </summary>
public sealed class ContextGraphBuilder
{
    #region Fields

    private readonly IReadOnlyList<string> _masters;
    private readonly string _selfPlugin;
    private readonly Dictionary<(string FormKey, ContextEntityKind Kind), ContextEntity> _entities = new();
    private readonly List<ContextEdge> _edges = [];

    public IReadOnlyList<ContextEntity> Entities => _entities.Values.ToList();
    public IReadOnlyList<ContextEdge> Edges => _edges;

    public ContextGraphBuilder(IReadOnlyList<string> masters, string selfPlugin)
    {
        _masters = masters;
        _selfPlugin = selfPlugin;
    }

    #endregion

    #region Record Inspection

    /// <summary>
    /// Extracts entity metadata and outgoing FormID edges for a single plugin record.
    /// </summary>
    public void InspectRecord(
        string recSig,
        string formKey,
        string edid,
        string fullName,
        List<EspSubrecordSlice> subs,
        SubrecordRegistry registry,
        string? parentDialFormKey)
    {
        if (TryMapEntityKind(recSig, out ContextEntityKind kind))
        {
            string meta = recSig == "NPC_" ? BuildNpcMetadataJson(subs) : "{}";
            _entities[(formKey, kind)] = new ContextEntity(formKey, kind, edid, fullName, meta);
        }

        if (recSig == "INFO" && !string.IsNullOrEmpty(parentDialFormKey))
            _edges.Add(new ContextEdge(formKey, parentDialFormKey, ContextEdgeKind.TopicParent));

        InspectSubrecordPointers(recSig, formKey, subs, registry);
    }

    /// <summary>
    /// Materializes a fast lookup from <c>INFO</c> / <c>DIAL</c> FormKey to speaker and owning quest.
    /// </summary>
    public Dictionary<string, (string? Speaker, string? Quest, string? Dial)> BuildInfoLinkIndex()
    {
        Dictionary<string, string> dialToQuest = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> infoToDial = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> infoToSpeaker = new(StringComparer.OrdinalIgnoreCase);

        foreach (ContextEdge edge in _edges)
        {
            if (edge.Kind == ContextEdgeKind.OwningQuest)
                dialToQuest.TryAdd(edge.FromFormKey, edge.ToFormKey);
            else if (edge.Kind == ContextEdgeKind.TopicParent)
                infoToDial.TryAdd(edge.FromFormKey, edge.ToFormKey);
            else if (edge.Kind == ContextEdgeKind.Speaker)
                infoToSpeaker.TryAdd(edge.FromFormKey, edge.ToFormKey);
        }

        Dictionary<string, (string? Speaker, string? Quest, string? Dial)> result = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string dialKey, string questKey) in dialToQuest)
            result[dialKey] = (null, questKey, dialKey);

        foreach ((string infoKey, string dialKey) in infoToDial)
        {
            dialToQuest.TryGetValue(dialKey, out string? questKey);
            infoToSpeaker.TryGetValue(infoKey, out string? speakerKey);
            result[infoKey] = (speakerKey, questKey, dialKey);
        }

        foreach ((string infoKey, string speakerKey) in infoToSpeaker)
        {
            if (!result.ContainsKey(infoKey))
                result[infoKey] = (speakerKey, null, null);
        }

        return result;
    }

    #endregion

    #region Pointer & Metadata Helpers

    private void InspectSubrecordPointers(string recSig, string formKey, List<EspSubrecordSlice> subs, SubrecordRegistry registry)
    {
        int ordinal = 0;
        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.PayloadLength >= 4 && registry.TryGetContextPointer(recSig, sub.Signature, out ContextEdgeKind edgeKind))
            {
                uint targetRaw = BinaryPrimitives.ReadUInt32LittleEndian(sub.Payload.Span[..4]);
                if (targetRaw != 0)
                {
                    string targetKey = FormKey.FromRawFormId(targetRaw, _masters, _selfPlugin).ToString();
                    _edges.Add(new ContextEdge(formKey, targetKey, edgeKind, ordinal++));
                }
            }
            else if (recSig == "INFO" && sub.Signature == "CTDA" && sub.PayloadLength >= 24)
            {
                ExtractCtdaSpeakerOrVoice(formKey, sub.Payload.Span, ordinal++);
            }
        }
    }

    private void ExtractCtdaSpeakerOrVoice(string infoFormKey, ReadOnlySpan<byte> ctda, int ordinal)
    {
        ushort functionIdx = BinaryPrimitives.ReadUInt16LittleEndian(ctda.Slice(8, 2));
        uint param1 = BinaryPrimitives.ReadUInt32LittleEndian(ctda.Slice(12, 4));
        if (param1 == 0)
            return;

        if (functionIdx == 72) // GetIsID(NPC_)
        {
            string npcKey = FormKey.FromRawFormId(param1, _masters, _selfPlugin).ToString();
            _edges.Add(new ContextEdge(infoFormKey, npcKey, ContextEdgeKind.Speaker, ordinal));
        }
        else if (functionIdx == 427) // GetIsVoiceType(VTYP)
        {
            string vtypKey = FormKey.FromRawFormId(param1, _masters, _selfPlugin).ToString();
            _edges.Add(new ContextEdge(infoFormKey, vtypKey, ContextEdgeKind.VoiceType, ordinal));
        }
    }

    private static string BuildNpcMetadataJson(List<EspSubrecordSlice> subs)
    {
        string gender = "MALE";
        foreach (EspSubrecordSlice sub in subs)
        {
            if (sub.Signature == "ACBS" && sub.PayloadLength >= 4)
            {
                uint acbsFlags = BinaryPrimitives.ReadUInt32LittleEndian(sub.Payload.Span[..4]);
                gender = (acbsFlags & 0x01) != 0 ? "FEMALE" : "MALE";
                break;
            }
        }

        return JsonSerializer.Serialize(new { gender });
    }

    private static bool TryMapEntityKind(string recSig, out ContextEntityKind kind)
    {
        kind = recSig switch
        {
            "NPC_" => ContextEntityKind.Npc,
            "VTYP" => ContextEntityKind.Vtyp,
            "RACE" => ContextEntityKind.Race,
            "QUST" => ContextEntityKind.Qust,
            "DIAL" => ContextEntityKind.Dial,
            "INFO" => ContextEntityKind.Info,
            "MGEF" => ContextEntityKind.Mgef,
            "SPEL" => ContextEntityKind.Spel,
            "BOOK" => ContextEntityKind.Book,
            _ => (ContextEntityKind)(-1)
        };
        return (int)kind >= 0;
    }

    #endregion
}
