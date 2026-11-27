using System.Security.Cryptography;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Tests.Fixtures;

namespace ModTranslator.Tests;

public sealed class EspRoundTripTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void ZeroEditWrite_PreservesExactSha256_OnSyntheticAndLocalPlugins()
    {
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile();
        byte[] syntheticBytes = SyntheticBethesdaFixtures.BuildSyntheticEspBytes(["Skyrim.esm", "Update.esm"]);
        EspPluginDocument doc = EspTlvReader.ReadBytes(syntheticBytes, "CompanionQuestMod.esp");
        byte[] rebuilt = EspSurgicalWriter.BuildPluginBytes(doc, registry, new Dictionary<string, string>());

        Assert.Equal(doc.Sha256Hex, Convert.ToHexStringLower(SHA256.HashData(rebuilt)));

        string inputsDir = Path.Combine(RepoRoot, "workspace", "inputs");
        if (!Directory.Exists(inputsDir))
            return;

        foreach (string espPath in Directory.EnumerateFiles(inputsDir, "*.esp", SearchOption.AllDirectories))
        {
            EspPluginDocument localDoc = EspTlvReader.ReadFile(espPath);
            byte[] localRebuilt = EspSurgicalWriter.BuildPluginBytes(localDoc, registry, new Dictionary<string, string>());
            Assert.Equal(localDoc.FileLength, localRebuilt.LongLength);
            Assert.Equal(localDoc.Sha256Hex, Convert.ToHexStringLower(SHA256.HashData(localRebuilt)));
        }
    }

    [Fact]
    public void SurgicalEditWrite_UpdatesCompressedUncompressedAndVmad_Cleanly()
    {
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile();
        byte[] espBytes = SyntheticBethesdaFixtures.BuildSyntheticEspBytes(["Skyrim.esm", "Update.esm"]);
        EspPluginDocument doc = EspTlvReader.ReadBytes(espBytes, "CompanionQuestMod.esp");
        EspExtractionBundle extracted = EspUnitExtractor.Extract(doc, registry);

        ExtractedTranslationUnit questUnit = extracted.Units.First(u => u.RecordSig == "QUST" && u.SubrecordSig == "FULL");
        ExtractedTranslationUnit bookUnit = extracted.Units.First(u => u.RecordSig == "BOOK" && u.SubrecordSig == "CNAM");
        ExtractedTranslationUnit vmadUnit = extracted.Units.First(u => u.StringTableKind == StringTableKind.Vmad);

        Dictionary<string, string> edits = new()
        {
            [questUnit.StableUnitKey] = "La Prueba del Compañero",
            [bookUnit.StableUnitKey] = "Diario de la Guardia del Norte en español.",
            [vmadUnit.StableUnitKey] = "Inspeccionar Estandarte"
        };

        byte[] patched = EspSurgicalWriter.BuildPluginBytes(doc, registry, edits);
        EspExtractionBundle reloaded = EspUnitExtractor.Extract(EspTlvReader.ReadBytes(patched, "CompanionQuestMod.esp"), registry);

        Assert.Equal("La Prueba del Compañero", reloaded.Units.First(u => u.StableUnitKey == questUnit.StableUnitKey).SourceText);
        Assert.Equal("Diario de la Guardia del Norte en español.", reloaded.Units.First(u => u.StableUnitKey == bookUnit.StableUnitKey).SourceText);
        Assert.Equal("Inspeccionar Estandarte", reloaded.Units.First(u => u.StableUnitKey == vmadUnit.StableUnitKey).SourceText);
        Assert.Equal(extracted.Units.Count, reloaded.Units.Count);
    }

    [Fact]
    public void CanonicalFormKeyAlignment_SurvivesMasterInsertionShift()
    {
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile();
        byte[] legacyEsp = SyntheticBethesdaFixtures.BuildSyntheticEspBytes(
            ["Skyrim.esm", "Update.esm"],
            questTitle: "La Prueba del Compañero",
            bookBody: "Diario de la Guardia del Norte.",
            infoLine: "Sígueme a Carrera Blanca, <Alias=Player>.");

        byte[] upstreamEsp = SyntheticBethesdaFixtures.BuildSyntheticEspBytes(
            ["Skyrim.esm", "Update.esm", "Dawnguard.esm"],
            questTitle: "A Companion's Trial",
            bookBody: "Journal of the Northern Watch.",
            infoLine: "Follow me to Whiterun, <Alias=Player>.");

        EspExtractionBundle legacy = EspUnitExtractor.Extract(EspTlvReader.ReadBytes(legacyEsp, "CompanionQuestMod.esp"), registry);
        EspExtractionBundle upstream = EspUnitExtractor.Extract(EspTlvReader.ReadBytes(upstreamEsp, "CompanionQuestMod.esp"), registry);

        IReadOnlyList<HarvestedPair> aligned = PluginPairHarvester.HarvestPair(upstream, legacy);
        Assert.True(aligned.Count >= 3, $"Expected >= 3 aligned pairs across master shift, got {aligned.Count}");
        Assert.Contains(aligned, p => p.TargetText == "Sígueme a Carrera Blanca, <Alias=Player>.");
    }
}
