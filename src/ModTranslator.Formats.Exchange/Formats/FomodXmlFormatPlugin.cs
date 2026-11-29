using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Formats.Exchange.Formats;

/// <summary>
/// <see cref="IGameFormatPlugin"/> for FOMOD installer <c>ModuleConfig.xml</c> files.
/// Extracts and surgically patches user-visible titles and descriptions while leaving <c>&lt;files&gt;</c>
/// and <c>&lt;conditionFlags&gt;</c> completely untouched.
/// </summary>
public sealed class FomodXmlFormatPlugin : IGameFormatPlugin
{
    public string PluginId => "fomod-xml";
    public IReadOnlyList<string> SupportedGameIds { get; } = ["skyrimse", "skyrimle", "fallout4", "starfield", "generic"];
    public IReadOnlyList<string> SupportedExtensions { get; } = [".xml"];
    public bool SupportsSurgicalWrite => true;

    public bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes)
    {
        if (!filePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return false;

        if (Path.GetFileName(filePath).Equals("ModuleConfig.xml", StringComparison.OrdinalIgnoreCase))
            return true;

        string head = Encoding.UTF8.GetString(headerBytes);
        return head.Contains("<config", StringComparison.OrdinalIgnoreCase) &&
               (head.Contains("moduleName", StringComparison.OrdinalIgnoreCase) || head.Contains("installSteps", StringComparison.OrdinalIgnoreCase));
    }

    public Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string fileName = Path.GetFileName(filePath);
        XDocument doc = XDocument.Load(filePath, LoadOptions.PreserveWhitespace);
        List<ExtractedTranslationUnit> units = [];

        WalkFomodNodes(doc, fileName, (stableKey, edid, subSig, idx, currentText, _) =>
        {
            if (string.IsNullOrWhiteSpace(currentText)) return;
            string sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(currentText)));
            units.Add(new ExtractedTranslationUnit(
                stableKey,
                $"FOMOD:{fileName}",
                "FOMOD",
                edid,
                subSig,
                idx,
                StringTableKind.KeyValue,
                null,
                null,
                PexSafetyTier.Na,
                currentText,
                sha,
                null,
                null,
                null,
                null));
        });

        progress?.Report(new IngestionProgress("extract", units.Count, units.Count, $"Extracted {units.Count} FOMOD XML strings"));
        return Task.FromResult(new FormatExtractionResult(fileName, ContainerKind.FomodXml, units, [], [], []));
    }

    public Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string fileName = Path.GetFileName(originalFilePath);
        XDocument doc = XDocument.Load(originalFilePath, LoadOptions.PreserveWhitespace);
        int written = 0;

        WalkFomodNodes(doc, fileName, (stableKey, _, _, _, _, setter) =>
        {
            if (translationsByStableKey.TryGetValue(stableKey, out string? translated) && !string.IsNullOrWhiteSpace(translated))
            {
                setter(translated);
                written++;
            }
        });

        string? outDir = Path.GetDirectoryName(Path.GetFullPath(outputFilePath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        doc.Save(outputFilePath, SaveOptions.DisableFormatting);
        return Task.FromResult(new FormatWriteResult(outputFilePath, written, Math.Max(0, translationsByStableKey.Count - written)));
    }

    private static void WalkFomodNodes(
        XDocument doc,
        string fileName,
        Action<string, string, string, int, string, Action<string>> visitor)
    {
        XElement? root = doc.Root;
        if (root is null) return;

        int ordinal = 0;
        XElement? moduleName = root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("moduleName", StringComparison.OrdinalIgnoreCase));
        if (moduleName is not null)
        {
            visitor($"FOMOD|{fileName}|moduleName|0", "moduleName", "NAME", ordinal++, moduleName.Value, v => moduleName.Value = v);
        }

        int stepIdx = 0;
        foreach (XElement step in root.Descendants().Where(e => e.Name.LocalName.Equals("installStep", StringComparison.OrdinalIgnoreCase)))
        {
            XAttribute? stepName = step.Attribute("name");
            if (stepName is not null)
                visitor($"FOMOD|{fileName}|step[{stepIdx}].name", $"step[{stepIdx}]", "NAME", ordinal++, stepName.Value, v => stepName.Value = v);

            int groupIdx = 0;
            foreach (XElement group in step.Descendants().Where(e => e.Name.LocalName.Equals("group", StringComparison.OrdinalIgnoreCase)))
            {
                XAttribute? groupName = group.Attribute("name");
                if (groupName is not null)
                    visitor($"FOMOD|{fileName}|step[{stepIdx}].group[{groupIdx}].name", $"step[{stepIdx}].group[{groupIdx}]", "NAME", ordinal++, groupName.Value, v => groupName.Value = v);

                int plugIdx = 0;
                foreach (XElement plug in group.Descendants().Where(e => e.Name.LocalName.Equals("plugin", StringComparison.OrdinalIgnoreCase)))
                {
                    string prefix = $"step[{stepIdx}].group[{groupIdx}].plugin[{plugIdx}]";
                    XAttribute? plugName = plug.Attribute("name");
                    if (plugName is not null)
                        visitor($"FOMOD|{fileName}|{prefix}.name", prefix, "NAME", ordinal++, plugName.Value, v => plugName.Value = v);

                    XElement? desc = plug.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("description", StringComparison.OrdinalIgnoreCase));
                    if (desc is not null)
                        visitor($"FOMOD|{fileName}|{prefix}.desc", prefix, "DESC", ordinal++, desc.Value, v => desc.Value = v);

                    plugIdx++;
                }

                groupIdx++;
            }

            stepIdx++;
        }
    }
}
