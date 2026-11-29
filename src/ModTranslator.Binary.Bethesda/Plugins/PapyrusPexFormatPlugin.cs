using System.Buffers.Binary;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Binary.Bethesda.Plugins;

/// <summary>
/// <see cref="IGameFormatPlugin"/> adapter wrapping <see cref="PexCallSiteAnalyzer"/>
/// and <see cref="PexSurgicalPatcher"/> for compiled Papyrus <c>.pex</c> scripts.
/// </summary>
public sealed class PapyrusPexFormatPlugin : IGameFormatPlugin
{
    public string PluginId => "bethesda-pex";
    public IReadOnlyList<string> SupportedGameIds { get; } = ["skyrimse", "skyrimle", "fallout4"];
    public IReadOnlyList<string> SupportedExtensions { get; } = [".pex"];
    public bool SupportsSurgicalWrite => true;

    public bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes)
    {
        if (headerBytes.Length >= 4)
        {
            uint magicBe = BinaryPrimitives.ReadUInt32BigEndian(headerBytes[..4]);
            if (magicBe == 0xFA57C0DEu)
                return true;
        }

        return filePath.EndsWith(".pex", StringComparison.OrdinalIgnoreCase);
    }

    public Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(filePath, allowlist);
        string relPath = $"scripts\\{Path.GetFileName(filePath)}";
        IReadOnlyList<ExtractedTranslationUnit> units = PexCallSiteAnalyzer.ToTranslationUnits(pex);
        progress?.Report(new IngestionProgress("extract", 1, 1, $"Extracted {units.Count} PEX strings"));

        return Task.FromResult(new FormatExtractionResult(relPath, ContainerKind.Pex, units, [], [], []));
    }

    public Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(originalFilePath, allowlist);
        Dictionary<int, string> byIndex = [];
        foreach ((string key, string value) in translationsByStableKey)
        {
            int lastPipe = key.LastIndexOf('|');
            if (lastPipe >= 0 && int.TryParse(key[(lastPipe + 1)..], out int idx))
                byIndex[idx] = value;
        }

        PexSurgicalPatcher.WritePatchedFile(pex, byIndex, outputFilePath);
        return Task.FromResult(new FormatWriteResult(outputFilePath, byIndex.Count, translationsByStableKey.Count - byIndex.Count));
    }
}
