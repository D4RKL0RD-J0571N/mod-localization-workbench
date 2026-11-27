using System.Text;
using System.Xml.Linq;

namespace ModTranslator.Formats.Exchange;

/// <summary>
/// Branch package descriptor passed to <see cref="FomodManifestBuilder"/>.
/// </summary>
public sealed record FomodBranchOption(
    string DisplayName,
    string Description,
    string SourceFolder,
    bool IsRecommended);

/// <summary>
/// Generates valid UTF-8 <c>fomod/info.xml</c> and <c>fomod/ModuleConfig.xml</c> installers
/// supporting dual-branch DSD/PEX selection and zero-duplication optional texture packs.
/// </summary>
public static class FomodManifestBuilder
{
    #region Manifest Generation

    /// <summary>
    /// Writes <c>fomod/info.xml</c> and <c>fomod/ModuleConfig.xml</c> into <paramref name="outputRootDir"/>.
    /// </summary>
    public static void WriteManifests(
        string outputRootDir,
        string modName,
        string author,
        string version,
        string website,
        string description,
        string requiredPluginFileName,
        IReadOnlyList<FomodBranchOption> branchOptions,
        string? postersFolderName = null)
    {
        string fomodDir = Path.Combine(outputRootDir, "fomod");
        Directory.CreateDirectory(fomodDir);

        WriteInfoXml(Path.Combine(fomodDir, "info.xml"), modName, author, version, website, description);
        WriteModuleConfigXml(Path.Combine(fomodDir, "ModuleConfig.xml"), modName, requiredPluginFileName, branchOptions, postersFolderName);
    }

    private static void WriteInfoXml(string path, string name, string author, string version, string website, string description)
    {
        XDocument info = new(
            new XElement("fomod",
                new XElement("Name", name),
                new XElement("Author", author),
                new XElement("Version", version),
                new XElement("Website", website),
                new XElement("Description", description),
                new XElement("Groups",
                    new XElement("element", "Translations"),
                    new XElement("element", "Quests and Adventures"))));

        File.WriteAllText(path, info.ToString(), new UTF8Encoding(false));
    }

    private static void WriteModuleConfigXml(
        string path,
        string moduleName,
        string requiredPlugin,
        IReadOnlyList<FomodBranchOption> branchOptions,
        string? postersFolderName)
    {
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        XElement steps = new("installSteps", new XAttribute("order", "Explicit"));
        steps.Add(BuildBranchStep(branchOptions));

        if (!string.IsNullOrEmpty(postersFolderName))
            steps.Add(BuildPosterStep(postersFolderName));

        XDocument doc = new(
            new XElement("config",
                new XAttribute(XNamespace.Xmlns + "xsi", xsi.NamespaceName),
                new XAttribute(xsi + "noNamespaceSchemaLocation", "http://qconsulting.ca/fo3/ModConfig5.0.xsd"),
                new XElement("moduleName", moduleName),
                new XElement("moduleDependencies",
                    new XAttribute("operator", "And"),
                    new XElement("fileDependency",
                        new XAttribute("file", requiredPlugin),
                        new XAttribute("state", "Active"))),
                steps));

        File.WriteAllText(path, doc.ToString(), new UTF8Encoding(false));
    }

    private static XElement BuildBranchStep(IReadOnlyList<FomodBranchOption> options)
    {
        XElement plugins = new("plugins", new XAttribute("order", "Explicit"));
        foreach (FomodBranchOption opt in options)
        {
            plugins.Add(new XElement("plugin",
                new XAttribute("name", opt.DisplayName),
                new XElement("description", opt.Description),
                new XElement("files",
                    new XElement("folder",
                        new XAttribute("source", opt.SourceFolder),
                        new XAttribute("destination", ""),
                        new XAttribute("priority", "0"))),
                new XElement("typeDescriptor",
                    new XElement("type", new XAttribute("name", opt.IsRecommended ? "Recommended" : "Optional")))));
        }

        return new XElement("installStep",
            new XAttribute("name", "1. Installed Base Version"),
            new XElement("optionalFileGroups",
                new XAttribute("order", "Explicit"),
                new XElement("group",
                    new XAttribute("name", "Select installed mod version"),
                    new XAttribute("type", "SelectExactlyOne"),
                    plugins)));
    }

    private static XElement BuildPosterStep(string postersFolderName)
    {
        XElement plugins = new("plugins", new XAttribute("order", "Explicit"),
            new XElement("plugin",
                new XAttribute("name", "Translated Posters (Spanish)"),
                new XElement("description", "Installs spell-checked localized poster textures without duplicating unmodified normal maps."),
                new XElement("files",
                    new XElement("folder",
                        new XAttribute("source", postersFolderName),
                        new XAttribute("destination", ""),
                        new XAttribute("priority", "0"))),
                new XElement("typeDescriptor", new XElement("type", new XAttribute("name", "Recommended")))),
            new XElement("plugin",
                new XAttribute("name", "None (Keep Original English Posters)"),
                new XElement("description", "Installs zero texture files so base mod posters remain intact."),
                new XElement("typeDescriptor", new XElement("type", new XAttribute("name", "Optional")))));

        return new XElement("installStep",
            new XAttribute("name", "2. Poster Textures"),
            new XElement("optionalFileGroups",
                new XAttribute("order", "Explicit"),
                new XElement("group",
                    new XAttribute("name", "Wanted Posters"),
                    new XAttribute("type", "SelectExactlyOne"),
                    plugins)));
    }

    #endregion
}
