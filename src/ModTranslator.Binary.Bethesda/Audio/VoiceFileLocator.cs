using System.Text.RegularExpressions;
using ModTranslator.Binary.Bethesda.Archives;

namespace ModTranslator.Binary.Bethesda.Audio;

/// <summary>
/// Resolved Bethesda voice audio asset located either on loose disk or inside a <c>.BSA</c> archive.
/// </summary>
public sealed record VoiceAssetMatch(
    string SourceKind,
    string VirtualPath,
    string PhysicalPath,
    string? ArchiveName,
    string Extension,
    string VoiceTypeFolder);

/// <summary>
/// Indexes loose <c>sound/voice/</c> trees and <c>.BSA</c> archives across configured roots to resolve
/// <c>INFO</c> dialogue audio (<c>.FUZ</c>, <c>.WAV</c>, <c>.XWM</c>) in <c>O(1)</c> time regardless of Creation Kit topic truncation.
/// </summary>
public sealed class VoiceFileLocator
{
    #region Fields & Index Cache

    private static readonly Regex VoiceFileSuffixRegex = new(
        @"_([0-9A-Fa-f]{6,8})_(\d+)\.(fuz|wav|xwm)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _sync = new();
    private string _cachedRootsSignature = string.Empty;
    private Dictionary<(string PluginLower, string FormHex6Lower, int ResponseIdx), List<VoiceAssetMatch>> _index = new();

    #endregion

    #region Public Lookup API

    /// <summary>
    /// Searches loose folders and <c>.BSA</c> archives in <paramref name="searchRoots"/> for a dialogue unit's voice file.
    /// </summary>
    public VoiceAssetMatch? FindVoiceFile(
        IEnumerable<string> searchRoots,
        string formKey,
        int subrecordIndex,
        string? preferredVoiceType = null)
    {
        if (string.IsNullOrWhiteSpace(formKey))
            return null;

        int colon = formKey.IndexOf(':');
        if (colon <= 0 || colon >= formKey.Length - 1)
            return null;

        string pluginLower = formKey[..colon].Trim().ToLowerInvariant();
        string rawHex = formKey[(colon + 1)..].Trim().ToLowerInvariant();
        string formHex6 = rawHex.Length >= 6 ? rawHex[^6..] : rawHex.PadLeft(6, '0');
        int responseIdx = Math.Max(1, subrecordIndex + 1);

        EnsureIndexed(searchRoots);

        List<VoiceAssetMatch>? candidates;
        lock (_sync)
        {
            if (!_index.TryGetValue((pluginLower, formHex6, responseIdx), out candidates) || candidates.Count == 0)
            {
                if (responseIdx > 1 && _index.TryGetValue((pluginLower, formHex6, 1), out var fallback))
                    candidates = fallback;
                else
                    return null;
            }
        }

        if (!string.IsNullOrWhiteSpace(preferredVoiceType))
        {
            VoiceAssetMatch? exactVoice = candidates.FirstOrDefault(c =>
                c.VoiceTypeFolder.Equals(preferredVoiceType, StringComparison.OrdinalIgnoreCase));
            if (exactVoice is not null)
                return exactVoice;
        }

        return candidates
            .OrderBy(c => c.SourceKind == "loose" ? 0 : 1)
            .ThenBy(c => c.Extension switch { ".fuz" => 0, ".wav" => 1, _ => 2 })
            .First();
    }

    /// <summary>
    /// Reads the raw bytes of a matched voice asset from disk or from inside its owning <c>.BSA</c> archive.
    /// </summary>
    public static byte[] ReadVoiceBytes(VoiceAssetMatch match)
    {
        if (match.SourceKind == "loose")
            return File.ReadAllBytes(match.PhysicalPath);

        using BsaArchiveReader bsa = BsaArchiveReader.Open(match.PhysicalPath);
        return bsa.ReadFileBytes(match.VirtualPath);
    }

    /// <summary>Forces the next lookup to rescan all configured voice folders and <c>.BSA</c> archives.</summary>
    public void InvalidateCache()
    {
        lock (_sync)
        {
            _cachedRootsSignature = string.Empty;
            _index.Clear();
        }
    }

    #endregion

    #region Indexing Helpers

    private void EnsureIndexed(IEnumerable<string> rawRoots)
    {
        List<string> validRoots = rawRoots
            .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string sig = string.Join("|", validRoots);
        lock (_sync)
        {
            if (sig == _cachedRootsSignature)
                return;

            Dictionary<(string, string, int), List<VoiceAssetMatch>> next = new();
            foreach (string root in validRoots)
            {
                IndexLooseVoiceDirectory(root, next);
                IndexBsaArchivesInRoot(root, next);
            }

            _index = next;
            _cachedRootsSignature = sig;
        }
    }

    private static void IndexLooseVoiceDirectory(string root, Dictionary<(string, string, int), List<VoiceAssetMatch>> index)
    {
        string voiceRoot = Directory.Exists(Path.Combine(root, "sound", "voice"))
            ? Path.Combine(root, "sound", "voice")
            : root;

        foreach (string file in EnumerateSafe(voiceRoot))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is not (".fuz" or ".wav" or ".xwm"))
                continue;

            string rel = Path.GetRelativePath(root, file).Replace('/', '\\');
            TryAddEntry(index, rel, file, null, "loose");
        }
    }

    private static void IndexBsaArchivesInRoot(string root, Dictionary<(string, string, int), List<VoiceAssetMatch>> index)
    {
        IEnumerable<string> bsaFiles;
        try { bsaFiles = Directory.EnumerateFiles(root, "*.bsa", SearchOption.TopDirectoryOnly); }
        catch { return; }

        foreach (string bsaPath in bsaFiles)
        {
            try
            {
                using BsaArchiveReader reader = BsaArchiveReader.Open(bsaPath);
                string archiveName = Path.GetFileName(bsaPath);
                foreach (string vp in reader.FilePaths)
                {
                    if (!vp.StartsWith("sound\\voice\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    TryAddEntry(index, vp, bsaPath, archiveName, "bsa");
                }
            }
            catch
            {
                // Skip unreadable or non-Skyrim archives cleanly without blocking other roots
            }
        }
    }

    private static void TryAddEntry(
        Dictionary<(string, string, int), List<VoiceAssetMatch>> index,
        string virtualPath,
        string physicalPath,
        string? archiveName,
        string sourceKind)
    {
        Match m = VoiceFileSuffixRegex.Match(virtualPath);
        if (!m.Success)
            return;

        string hexRaw = m.Groups[1].Value.ToLowerInvariant();
        string hex6 = hexRaw.Length >= 6 ? hexRaw[^6..] : hexRaw.PadLeft(6, '0');
        if (!int.TryParse(m.Groups[2].Value, out int respIdx))
            respIdx = 1;

        string[] parts = virtualPath.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string? plugin = parts.FirstOrDefault(p =>
            p.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".esl", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(plugin))
            return;

        int pluginIdx = Array.IndexOf(parts, plugin);
        string voiceFolder = pluginIdx + 1 < parts.Length - 1 ? parts[pluginIdx + 1] : string.Empty;
        string ext = $".{m.Groups[3].Value.ToLowerInvariant()}";

        var key = (plugin.ToLowerInvariant(), hex6, respIdx);
        if (!index.TryGetValue(key, out List<VoiceAssetMatch>? list))
        {
            list = [];
            index[key] = list;
        }

        list.Add(new VoiceAssetMatch(sourceKind, virtualPath, physicalPath, archiveName, ext, voiceFolder));
    }

    private static IEnumerable<string> EnumerateSafe(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories);
        }
        catch
        {
            return [];
        }
    }

    #endregion
}
