using System.Buffers.Binary;
using System.Text;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Plugins;
using ModTranslator.Binary.Bethesda.Strings;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Tests;

public sealed class BaseGameHarvesterTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"mt_harv_test_{Guid.NewGuid():N}");

    public BaseGameHarvesterTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public void HarvestFromDataDirectory_ResolvesOverrideFormKeyToOriginalMasterViaTes4Mast()
    {
        string dataDir = Path.Combine(_tempDir, "Data");
        string stringsDir = Path.Combine(dataDir, "Strings");
        Directory.CreateDirectory(stringsDir);

        // Synthetic localized Dawnguard.esm with MAST = ["Skyrim.esm", "Update.esm"]
        // Record 1: 0x00012EB7 (masterIndex=0 => MUST resolve to Skyrim.esm:00012EB7, NOT Dawnguard.esm:00012EB7!)
        // Record 2: 0x02000801 (masterIndex=2 => owned by Dawnguard.esm => Dawnguard.esm:000801)
        byte[] dawnguardBytes = BuildLocalizedPluginBytes(
            masters: ["Skyrim.esm", "Update.esm"],
            records:
            [
                (RawFormId: 0x00012EB7u, Edid: "IronSword", FullStringId: 100u),
                (RawFormId: 0x02000801u, Edid: "DLC1Crossbow", FullStringId: 101u)
            ]);
        File.WriteAllBytes(Path.Combine(dataDir, "Dawnguard.esm"), dawnguardBytes);

        byte[] enStrings = StringsTableCodec.WriteBytes(new Dictionary<uint, string>
        {
            [100u] = "Iron Sword",
            [101u] = "Crossbow"
        }, lengthPrefixed: false, Encoding.UTF8);
        byte[] esStrings = StringsTableCodec.WriteBytes(new Dictionary<uint, string>
        {
            [100u] = "Espada de hierro",
            [101u] = "Ballesta"
        }, lengthPrefixed: false, Encoding.UTF8);

        File.WriteAllBytes(Path.Combine(stringsDir, "Dawnguard_English.STRINGS"), enStrings);
        File.WriteAllBytes(Path.Combine(stringsDir, "Dawnguard_Spanish.STRINGS"), esStrings);

        BaseGameStringsHarvester harvester = new();
        IReadOnlyList<HarvestedPluginDictionaryBatch> batches = harvester.HarvestFromDataDirectory(
            dataDir, "en", "es", SubrecordRegistry.LoadFromFile(), includeCreationClub: false);

        Assert.Single(batches);
        IReadOnlyList<DictionaryEntryInput> entries = batches[0].Entries;
        Assert.Equal(2, entries.Count);

        // Audit #1 check: override MUST have canonical 6-hex master FormKey Skyrim.esm:012EB7!
        DictionaryEntryInput sword = Assert.Single(entries, e => e.SourceText == "Iron Sword");
        Assert.Equal("Skyrim.esm:012EB7", sword.FormKey);
        Assert.Equal("Espada de hierro", sword.TargetText);
        Assert.Equal(SemanticDomain.Items, sword.Domain);

        DictionaryEntryInput crossbow = Assert.Single(entries, e => e.SourceText == "Crossbow");
        Assert.Equal("Dawnguard.esm:000801", crossbow.FormKey);
        Assert.Equal("Ballesta", crossbow.TargetText);

        // Verify downstream N1 exact-identity hit works seamlessly using harvested .locdict
        string dictPath = Path.Combine(_tempDir, "harvested.locdict");
        using (LocDictStore store = LocDictStore.OpenOrCreate(dictPath, "skyrim-es", "Skyrim ES", tierKind: DictionaryTierKind.OfficialBase))
            store.IngestEntries(batches[0].PluginName, DictionarySourceKind.BaseGameBsa, batches[0].SourceSha256, entries);

        StackedDictionaryMatcher matcher = new(StackedDictionarySnapshot.Build([new ActiveDictionaryRef("skyrim-es", dictPath, true, 1, DictionaryTierKind.OfficialBase)]));
        CascadeMatchResult hit = matcher.EvaluateUnit(1, "Skyrim.esm:012EB7", "WEAP", "FULL", "Iron Sword", DictionaryRigorConfig.Conservative);
        Assert.Equal(CascadeMatchLevel.N1ExactIdentity, hit.Level);
        Assert.Equal("Espada de hierro", hit.ProposedTargetText);
        Assert.True(hit.ConfidencePct >= 99.0);
    }

    [Fact]
    public void DictionaryInterchangeCodec_RoundTripsJsonTsvAndTmxLosslessly()
    {
        string srcDict = Path.Combine(_tempDir, "source.locdict");
        using (LocDictStore store = LocDictStore.OpenOrCreate(srcDict, "community-es", "Community ES", "skyrimse", "en", "es"))
        {
            store.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha",
            [
                new DictionaryEntryInput("Skyrim.esm:00012EB7", "WEAP", "FULL", SemanticDomain.Items, "Iron Sword", "Espada de hierro", 1.0),
                new DictionaryEntryInput("Skyrim.esm:0001397E", "LCTN", "FULL", SemanticDomain.Places, "Whiterun", "Carrera Blanca", 0.95)
            ]);

            string jsonPath = Path.Combine(_tempDir, "share.locdict.json");
            string tsvPath = Path.Combine(_tempDir, "share.tsv");
            string tmxPath = Path.Combine(_tempDir, "share.tmx");

            Assert.Equal(2, DictionaryInterchangeCodec.ExportToJson(store, jsonPath));
            Assert.Equal(2, DictionaryInterchangeCodec.ExportToTsv(store, tsvPath));
            Assert.Equal(2, DictionaryInterchangeCodec.ExportToTmx(store, tmxPath));

            foreach ((string kind, Func<LocDictStore, int> importer) in new (string, Func<LocDictStore, int>)[]
            {
                ("json", s => DictionaryInterchangeCodec.ImportFromJson(s, jsonPath)),
                ("tsv", s => DictionaryInterchangeCodec.ImportFromTsv(s, tsvPath)),
                ("tmx", s => DictionaryInterchangeCodec.ImportFromTmx(s, tmxPath))
            })
            {
                string targetDict = Path.Combine(_tempDir, $"reimported_{kind}.locdict");
                using LocDictStore reimported = LocDictStore.OpenOrCreate(targetDict, $"re-{kind}", $"Re {kind}", "skyrimse", "en", "es");
                Assert.Equal(2, importer(reimported));
                IReadOnlyList<PortableDictionaryEntry> rows = reimported.ExportAllEntries();
                Assert.Contains(rows, r => r.FormKey == "Skyrim.esm:00012EB7" && r.SemanticDomain == "ITEMS" && r.TargetText == "Espada de hierro");
                Assert.Contains(rows, r => r.FormKey == "Skyrim.esm:0001397E" && r.SemanticDomain == "PLACES" && r.TargetText == "Carrera Blanca");
            }
        }
    }

    #region Synthetic Localized Plugin Builder

    private static byte[] BuildLocalizedPluginBytes(
        IReadOnlyList<string> masters,
        IReadOnlyList<(uint RawFormId, string Edid, uint FullStringId)> records)
    {
        using MemoryStream tes4Payload = new();
        WriteSubrecord(tes4Payload, "HEDR", new byte[12]);
        foreach (string master in masters)
        {
            WriteSubrecord(tes4Payload, "MAST", NullTerm(master));
            WriteSubrecord(tes4Payload, "DATA", new byte[8]);
        }

        // TES4 flags: 0x00000081 (ESM | Localized)
        byte[] tes4Rec = BuildRecord("TES4", flags: 0x00000081u, formId: 0u, tes4Payload.ToArray());

        using MemoryStream grupBody = new();
        foreach (var (rawFormId, edid, fullStringId) in records)
        {
            using MemoryStream recPayload = new();
            WriteSubrecord(recPayload, "EDID", NullTerm(edid));
            byte[] strIdBytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(strIdBytes, fullStringId);
            WriteSubrecord(recPayload, "FULL", strIdBytes);
            byte[] weapRec = BuildRecord("WEAP", flags: 0u, formId: rawFormId, recPayload.ToArray());
            grupBody.Write(weapRec);
        }

        byte[] grupBytes = BuildTopGrup("WEAP", grupBody.ToArray());
        using MemoryStream full = new();
        full.Write(tes4Rec);
        full.Write(grupBytes);
        return full.ToArray();
    }

    private static byte[] BuildRecord(string sig, uint flags, uint formId, byte[] payload)
    {
        byte[] hdr = new byte[24];
        Encoding.ASCII.GetBytes(sig, hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(4, 4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(8, 4), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(12, 4), formId);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(20, 2), 44); // Skyrim SE form version

        byte[] result = new byte[24 + payload.Length];
        hdr.CopyTo(result, 0);
        payload.CopyTo(result, 24);
        return result;
    }

    private static byte[] BuildTopGrup(string labelSig, byte[] body)
    {
        byte[] hdr = new byte[24];
        Encoding.ASCII.GetBytes("GRUP", hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(4, 4), (uint)(24 + body.Length));
        Encoding.ASCII.GetBytes(labelSig, hdr.AsSpan(8, 4));
        BinaryPrimitives.WriteInt32LittleEndian(hdr.AsSpan(12, 4), 0); // Top-level GRUP

        byte[] result = new byte[24 + body.Length];
        hdr.CopyTo(result, 0);
        body.CopyTo(result, 24);
        return result;
    }

    private static void WriteSubrecord(Stream stream, string sig, byte[] payload)
    {
        byte[] hdr = new byte[6];
        Encoding.ASCII.GetBytes(sig, hdr.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(hdr.AsSpan(4, 2), (ushort)payload.Length);
        stream.Write(hdr);
        stream.Write(payload);
    }

    private static byte[] NullTerm(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        byte[] res = new byte[bytes.Length + 1];
        bytes.CopyTo(res, 0);
        return res;
    }

    #endregion
}
