using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ModTranslator.Tests.Fixtures;

/// <summary>
/// Builds deterministic, spec-compliant Skyrim SE binary fixtures (<c>.ESP</c> and <c>.PEX</c>) in memory
/// so all test suites execute independently without requiring external mod archives.
/// </summary>
internal static class SyntheticBethesdaFixtures
{
    #region Synthetic ESP Builder

    /// <summary>
    /// Builds a valid Skyrim SE <c>.ESP</c> plugin containing <c>TES4</c>, <c>QUST</c>, <c>NPC_</c>,
    /// <c>DIAL</c> + TopicChildren <c>INFO</c> (with <c>VMAD</c> v5), and a <c>ZLib</c>-compressed <c>BOOK</c>.
    /// </summary>
    public static byte[] BuildSyntheticEspBytes(
        IReadOnlyList<string> masters,
        string questTitle = "A Companion's Trial",
        string bookBody = "Journal of the Northern Watch.",
        string npcName = "Elara",
        string infoLine = "Follow me to Whiterun, <Alias=Player>.",
        string vmadPrompt = "Inspect Banner")
    {
        uint selfPrefix = (uint)masters.Count << 24;
        uint questId = selfPrefix | 0x000800;
        uint npcId = selfPrefix | 0x000801;
        uint dialId = selfPrefix | 0x000802;
        uint infoId = selfPrefix | 0x000803;
        uint bookId = selfPrefix | 0x000804;

        using MemoryStream ms = new();
        WriteRecord(ms, "TES4", 0, 0, BuildTes4Payload(masters));
        WriteTopGroup(ms, "QUST", [BuildRecordBytes("QUST", 0, questId, BuildQuestPayload("CQ_Quest01", questTitle))]);
        WriteTopGroup(ms, "NPC_", [BuildRecordBytes("NPC_", 0, npcId, BuildNpcPayload("CQ_Elara", npcName))]);
        WriteTopGroup(ms, "DIAL", BuildDialogueTree(dialId, questId, infoId, npcId, infoLine, vmadPrompt));
        WriteTopGroup(ms, "BOOK", [BuildRecordBytes("BOOK", 0x00040000, bookId, CompressZlib(BuildBookPayload("CQ_Journal01", "Watch Journal", bookBody)))]);
        return ms.ToArray();
    }

    private static byte[] BuildTes4Payload(IReadOnlyList<string> masters)
    {
        using MemoryStream ms = new();
        byte[] hedr = new byte[12];
        BinaryPrimitives.WriteSingleLittleEndian(hedr.AsSpan(0, 4), 1.70f);
        BinaryPrimitives.WriteInt32LittleEndian(hedr.AsSpan(4, 4), 8);
        BinaryPrimitives.WriteInt32LittleEndian(hedr.AsSpan(8, 4), 0x900);
        WriteSubrecord(ms, "HEDR", hedr);
        WriteSubrecord(ms, "CNAM", EncodeZ("TestAuthor"));
        foreach (string master in masters)
        {
            WriteSubrecord(ms, "MAST", EncodeZ(master));
            WriteSubrecord(ms, "DATA", new byte[8]);
        }
        return ms.ToArray();
    }

    private static List<byte[]> BuildDialogueTree(uint dialId, uint questId, uint infoId, uint npcId, string infoLine, string vmadPrompt)
    {
        byte[] dialRec = BuildRecordBytes("DIAL", 0, dialId, ConcatSubs(
            Sub("EDID", EncodeZ("CQ_Topic01")),
            Sub("FULL", EncodeZ("Tell me about Whiterun.")),
            Sub("QNAM", U32Bytes(questId))));

        byte[] infoRec = BuildRecordBytes("INFO", 0, infoId, ConcatSubs(
            Sub("EDID", EncodeZ("CQ_Info01")),
            Sub("ANAM", U32Bytes(npcId)),
            Sub("NAM1", EncodeZ(infoLine)),
            Sub("VMAD", BuildVmadV5("CQ_InfoFrag", "PromptLabel", vmadPrompt))));

        byte[] childGroup = BuildGroupBytes(U32Bytes(dialId), 7, [infoRec]);
        return [dialRec, childGroup];
    }

    private static byte[] BuildVmadV5(string scriptName, string propName, string propValue)
    {
        using MemoryStream ms = new();
        WriteU16Le(ms, 5); // version
        WriteU16Le(ms, 2); // objFormat
        WriteU16Le(ms, 1); // scriptCount
        WriteWStrLe(ms, scriptName);
        ms.WriteByte(0); // script status
        WriteU16Le(ms, 1); // propCount
        WriteWStrLe(ms, propName);
        ms.WriteByte(2); // string property
        ms.WriteByte(1); // status
        WriteWStrLe(ms, propValue);
        return ms.ToArray();
    }

    #endregion

    #region Synthetic PEX Builder

    /// <summary>
    /// Builds a valid Skyrim SE Big-Endian <c>.PEX</c> binary exercising <c>Pages[]</c>,
    /// <c>AddToggleOption</c>, <c>AddToggleOptionST</c>, <c>SetInfoText</c>, <c>GotoState</c>, and <c>CmpEq</c>.
    /// </summary>
    public static byte[] BuildSyntheticPexBytes()
    {
        string[] table =
        [
            "", "CQ_McmConfigScript", "SKI_ConfigBase", "Pages", "::Pages_var", "General",
            "OnPageReset", "AddToggleOption", "Enable Companion AI", "AddToggleOptionST",
            "OPT_TOGGLE_ST", "Combat Stance", "SetInfoText", "Configures companion behavior.",
            "GotoState", "None", "::NoneVar", "String", "Int", "self", "InternalToken", "UnclassifiedLabel"
        ];

        using MemoryStream ms = new();
        ms.Write([0xFA, 0x57, 0xC0, 0xDE, 3, 2]);
        WriteU16Be(ms, 1); // gameId = Skyrim
        ms.Write(new byte[8]); // compileTime
        WriteWStrBe(ms, "CQ_McmConfigScript.psc");
        WriteWStrBe(ms, "builder");
        WriteWStrBe(ms, "workstation");

        WriteU16Be(ms, (ushort)table.Length);
        foreach (string s in table) WriteWStrBe(ms, s);

        ms.WriteByte(0); // hasDebug = 0
        WriteU16Be(ms, 0); // userFlags = 0
        WriteU16Be(ms, 1); // objectCount = 1
        WriteU16Be(ms, 1); // object name = CQ_McmConfigScript

        byte[] objBody = BuildPexObjectBody();
        WriteU32Be(ms, (uint)(objBody.Length + 4));
        ms.Write(objBody);
        return ms.ToArray();
    }

    private static byte[] BuildPexObjectBody()
    {
        using MemoryStream ms = new();
        WriteU16Be(ms, 2); // parent = SKI_ConfigBase
        WriteU16Be(ms, 0); // docString
        WriteU32Be(ms, 0); // userFlags
        WriteU16Be(ms, 0); // autoStateName
        WriteU16Be(ms, 1); // varCount = 1
        WriteU16Be(ms, 4); // ::Pages_var
        WriteU16Be(ms, 17); // String
        WriteU32Be(ms, 0);
        ms.WriteByte(0); // default none
        WriteU16Be(ms, 0); // propCount
        WriteU16Be(ms, 1); // stateCount
        WriteU16Be(ms, 0); // default state ""
        WriteU16Be(ms, 1); // funcCount
        WriteU16Be(ms, 6); // OnPageReset
        WriteU16Be(ms, 15); // return None
        WriteU16Be(ms, 0); // doc
        WriteU32Be(ms, 0);
        ms.WriteByte(0);
        WriteU16Be(ms, 0); // params
        WriteU16Be(ms, 0); // locals
        WritePexInstructions(ms);
        return ms.ToArray();
    }

    private static void WritePexInstructions(MemoryStream ms)
    {
        WriteU16Be(ms, 6); // insnCount
        ms.WriteByte(0x21); WriteOp(ms, 1, 4); WriteOpInt(ms, 0); WriteOp(ms, 2, 5);
        ms.WriteByte(0x17); WriteOp(ms, 1, 7); WriteOp(ms, 1, 19); WriteOp(ms, 1, 16); WriteOpInt(ms, 1); WriteOp(ms, 2, 8);
        ms.WriteByte(0x17); WriteOp(ms, 1, 9); WriteOp(ms, 1, 19); WriteOp(ms, 1, 16); WriteOpInt(ms, 2); WriteOp(ms, 2, 10); WriteOp(ms, 2, 11);
        ms.WriteByte(0x17); WriteOp(ms, 1, 12); WriteOp(ms, 1, 19); WriteOp(ms, 1, 16); WriteOpInt(ms, 1); WriteOp(ms, 2, 13);
        ms.WriteByte(0x17); WriteOp(ms, 1, 14); WriteOp(ms, 1, 19); WriteOp(ms, 1, 16); WriteOpInt(ms, 1); WriteOp(ms, 2, 10);
        ms.WriteByte(0x0D); WriteOp(ms, 1, 16); WriteOp(ms, 2, 21);
    }

    #endregion

    #region Low-Level Binary Helpers

    private static byte[] BuildQuestPayload(string edid, string title) => ConcatSubs(Sub("EDID", EncodeZ(edid)), Sub("FULL", EncodeZ(title)));
    private static byte[] BuildNpcPayload(string edid, string name) => ConcatSubs(Sub("EDID", EncodeZ(edid)), Sub("FULL", EncodeZ(name)), Sub("ACBS", [1, 0, 0, 0]));
    private static byte[] BuildBookPayload(string edid, string title, string body) => ConcatSubs(Sub("EDID", EncodeZ(edid)), Sub("FULL", EncodeZ(title)), Sub("CNAM", EncodeZ(body)));

    private static void WriteTopGroup(Stream s, string fourCc, IReadOnlyList<byte[]> items) =>
        s.Write(BuildGroupBytes(Encoding.ASCII.GetBytes(fourCc), 0, items));

    private static byte[] BuildGroupBytes(byte[] label, int groupType, IReadOnlyList<byte[]> items)
    {
        int bodyLen = items.Sum(x => x.Length);
        byte[] hdr = new byte[24];
        Encoding.ASCII.GetBytes("GRUP", hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(4, 4), (uint)(24 + bodyLen));
        label.CopyTo(hdr, 8);
        BinaryPrimitives.WriteInt32LittleEndian(hdr.AsSpan(12, 4), groupType);
        using MemoryStream ms = new(24 + bodyLen);
        ms.Write(hdr);
        foreach (byte[] item in items) ms.Write(item);
        return ms.ToArray();
    }

    private static void WriteRecord(Stream s, string sig, uint flags, uint formId, byte[] payload) =>
        s.Write(BuildRecordBytes(sig, flags, formId, payload));

    private static byte[] BuildRecordBytes(string sig, uint flags, uint formId, byte[] payload)
    {
        byte[] buf = new byte[24 + payload.Length];
        Encoding.ASCII.GetBytes(sig, buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(12, 4), formId);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(20, 2), 44);
        payload.CopyTo(buf, 24);
        return buf;
    }

    private static byte[] CompressZlib(byte[] raw)
    {
        using MemoryStream ms = new();
        ms.Write(U32Bytes((uint)raw.Length));
        using (ZLibStream zlib = new(ms, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw);
        return ms.ToArray();
    }

    private static byte[] Sub(string sig, byte[] payload)
    {
        byte[] buf = new byte[6 + payload.Length];
        Encoding.ASCII.GetBytes(sig, buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), (ushort)payload.Length);
        payload.CopyTo(buf, 6);
        return buf;
    }

    private static void WriteSubrecord(Stream s, string sig, byte[] payload) => s.Write(Sub(sig, payload));
    private static byte[] ConcatSubs(params byte[][] parts) => parts.SelectMany(x => x).ToArray();
    private static byte[] EncodeZ(string text) => [.. Encoding.UTF8.GetBytes(text), 0];
    private static byte[] U32Bytes(uint val) { byte[] b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, val); return b; }
    private static void WriteU16Le(Stream s, ushort v) { byte[] b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, v); s.Write(b); }
    private static void WriteWStrLe(Stream s, string t) { byte[] b = Encoding.UTF8.GetBytes(t); WriteU16Le(s, (ushort)b.Length); s.Write(b); }
    private static void WriteU16Be(Stream s, ushort v) { byte[] b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); s.Write(b); }
    private static void WriteU32Be(Stream s, uint v) { byte[] b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); s.Write(b); }
    private static void WriteWStrBe(Stream s, string t) { byte[] b = Encoding.UTF8.GetBytes(t); WriteU16Be(s, (ushort)b.Length); s.Write(b); }
    private static void WriteOp(Stream s, byte kind, ushort idx) { s.WriteByte(kind); WriteU16Be(s, idx); }
    private static void WriteOpInt(Stream s, int val) { s.WriteByte(3); WriteU32Be(s, (uint)val); }

    #endregion
}
