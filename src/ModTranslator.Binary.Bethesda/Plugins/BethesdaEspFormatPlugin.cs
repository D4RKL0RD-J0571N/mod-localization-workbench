using System.Text;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Binary.Bethesda.Plugins;

/// <summary>
/// <see cref="IGameFormatPlugin"/> adapter wrapping <see cref="EspTlvReader"/>, <see cref="EspUnitExtractor"/>,
/// and <see cref="EspSurgicalWriter"/> for Bethesda <c>.esp</c>/<c>.esm</c>/<c>.esl</c> plugins.
/// </summary>
public sealed class BethesdaEspFormatPlugin : IGameFormatPlugin
{
    public string PluginId => "bethesda-esp";
    public IReadOnlyList<string> SupportedGameIds { get; } = ["skyrimse", "skyrimle", "fallout4", "starfield"];
    public IReadOnlyList<string> SupportedExtensions { get; } = [".esp", ".esm", ".esl"];
    public bool SupportsSurgicalWrite => true;

    public bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes)
    {
        if (headerBytes.Length >= 4 && Encoding.ASCII.GetString(headerBytes[..4]) == "TES4")
            return true;

        string ext = Path.GetExtension(filePath);
        return ext.Equals(".esp", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".esm", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".esl", StringComparison.OrdinalIgnoreCase);
    }

    public Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile(options.ConfigPath);
        progress?.Report(new IngestionProgress("read", 0, 1, $"Reading {Path.GetFileName(filePath)}"));

        EspPluginDocument doc = EspTlvReader.ReadFile(filePath);
        EspExtractionBundle bundle = EspUnitExtractor.Extract(doc, registry);
        progress?.Report(new IngestionProgress("extract", 1, 1, $"Extracted {bundle.Units.Count} units"));

        ContainerKind kind = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".esm" => ContainerKind.Esm,
            ".esl" => ContainerKind.Esl,
            _ => ContainerKind.Esp
        };

        FormatExtractionResult res = new(
            doc.FileName,
            kind,
            bundle.Units,
            bundle.Entities,
            bundle.Edges,
            doc.Masters,
            doc.Tes4Header.Flags);
        return Task.FromResult(res);
    }

    public Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile();
        EspPluginDocument doc = EspTlvReader.ReadFile(originalFilePath);
        byte[] patched = EspSurgicalWriter.BuildPluginBytes(doc, registry, translationsByStableKey);

        string? outDir = Path.GetDirectoryName(Path.GetFullPath(outputFilePath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        File.WriteAllBytes(outputFilePath, patched);
        return Task.FromResult(new FormatWriteResult(outputFilePath, translationsByStableKey.Count, 0));
    }
}
