using System.Security.Cryptography;
using System.Text;
using ModTranslator.Binary.Bethesda.Archives;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Binary.Bethesda.Strings;
using ModTranslator.Domain.Models;
using ModTranslator.Tests.Fixtures;

namespace ModTranslator.Tests;

public sealed class PexAndStringsTests
{
    private static string RepoRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    [Fact]
    public void PexAnalyzerAndPatcher_Enforces3TierSafety_AndZeroEditSha256()
    {
        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        byte[] syntheticPex = SyntheticBethesdaFixtures.BuildSyntheticPexBytes();
        var (rawDoc, funcs, locked) = PexReader.ReadBytes(syntheticPex, "CQ_McmConfigScript.pex");
        PexDocument pex = PexCallSiteAnalyzer.AnalyzeParsed(rawDoc, funcs, locked, allowlist);

        byte[] zeroEdit = PexSurgicalPatcher.BuildPatchedBytes(pex, new Dictionary<int, string>(), pex.Sha256Hex);
        Assert.Equal(pex.Sha256Hex, Convert.ToHexStringLower(SHA256.HashData(zeroEdit)));

        PexStringEntry toggleLabel = pex.AnalyzedStrings.First(s => s.Value == "Enable Companion AI");
        PexStringEntry stateStLabel = pex.AnalyzedStrings.First(s => s.Value == "Combat Stance");
        PexStringEntry stateStId = pex.AnalyzedStrings.First(s => s.Value == "OPT_TOGGLE_ST");
        PexStringEntry pagesLabel = pex.AnalyzedStrings.First(s => s.Value == "General");
        PexStringEntry tier2Label = pex.AnalyzedStrings.First(s => s.Value == "UnclassifiedLabel");

        Assert.Equal(PexSafetyTier.Tier1UiSafe, toggleLabel.SafetyTier);
        Assert.Equal(PexSafetyTier.Tier1UiSafe, stateStLabel.SafetyTier);
        Assert.Equal(PexSafetyTier.Tier1UiSafe, pagesLabel.SafetyTier);
        Assert.Equal(PexSafetyTier.Tier3StructuralLocked, stateStId.SafetyTier);
        Assert.Equal(PexSafetyTier.Tier2ReviewGated, tier2Label.SafetyTier);

        byte[] patched = PexSurgicalPatcher.BuildPatchedBytes(pex, new Dictionary<int, string> { [toggleLabel.Index] = "Activar IA de Compañero" }, pex.Sha256Hex);
        var (reRaw, _, _) = PexReader.ReadBytes(patched, pex.FileName);
        Assert.Equal("Activar IA de Compañero", reRaw.RawStringTable[toggleLabel.Index]);

        Assert.Throws<InvalidOperationException>(() =>
            PexSurgicalPatcher.BuildPatchedBytes(pex, new Dictionary<int, string> { [stateStId.Index] = "MutatedState" }, pex.Sha256Hex));
        Assert.Throws<InvalidOperationException>(() =>
            PexSurgicalPatcher.BuildPatchedBytes(pex, new Dictionary<int, string> { [toggleLabel.Index] = "Ok" }, "deadbeef"));
    }

    [Fact]
    public void PexZeroEditRoundTrip_PassesOnLocalInputsIfPresent()
    {
        string inputsDir = Path.Combine(RepoRoot, "workspace", "inputs");
        if (!Directory.Exists(inputsDir))
            return;

        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        foreach (string pexPath in Directory.EnumerateFiles(inputsDir, "*.pex", SearchOption.AllDirectories))
        {
            PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(pexPath, allowlist);
            byte[] zeroEdit = PexSurgicalPatcher.BuildPatchedBytes(pex, new Dictionary<int, string>(), pex.Sha256Hex);
            Assert.Equal(pex.Sha256Hex, Convert.ToHexStringLower(SHA256.HashData(zeroEdit)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StringsTableCodec_RoundTrips_StandardAndLengthPrefixed(bool lengthPrefixed)
    {
        Dictionary<uint, string> input = new()
        {
            [1] = "Elara la Guardiana",
            [42] = "Bienvenido a Carrera Blanca, Sangre de Dragón."
        };
        byte[] raw = StringsTableCodec.WriteBytes(input, lengthPrefixed, Encoding.UTF8);
        Dictionary<uint, string> parsed = StringsTableCodec.ReadBytes(raw, lengthPrefixed, Encoding.UTF8);

        Assert.Equal(input.Count, parsed.Count);
        Assert.Equal(input[42], parsed[42]);
    }

    [Fact]
    public void Lz4FrameDecoder_DecodesValidUncompressedFrame()
    {
        byte[] payload = "SkyrimSE-LZ4-Test"u8.ToArray();
        using MemoryStream ms = new();
        ms.Write([0x04, 0x22, 0x4D, 0x18, 0x60, 0x70, 0x73]);
        ms.Write(BitConverter.GetBytes((uint)payload.Length | 0x80000000u));
        ms.Write(payload);
        ms.Write(BitConverter.GetBytes(0u));

        byte[] decoded = Lz4FrameDecoder.DecompressFrame(ms.ToArray(), payload.Length);
        Assert.Equal(payload, decoded);
    }
}
