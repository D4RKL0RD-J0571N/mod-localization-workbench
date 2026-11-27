using System.Buffers.Binary;
using System.Text;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Pex;

/// <summary>
/// Rewrites only the string-table bytes of a compiled <c>.PEX</c> script while verifying
/// upstream SHA-256 identity and blocking structural-tier mutations.
/// </summary>
public static class PexSurgicalPatcher
{
    private const int MaxPexUtf8Bytes = 36863;

    #region Public Patch API

    /// <summary>
    /// Builds a patched <c>.PEX</c> binary buffer, preserving header and bytecode segments bit-for-bit.
    /// </summary>
    public static byte[] BuildPatchedBytes(
        PexDocument doc,
        IReadOnlyDictionary<int, string> replacementsByStringIndex,
        string? expectedSourceSha256 = null)
    {
        if (!string.IsNullOrEmpty(expectedSourceSha256) &&
            !string.Equals(doc.Sha256Hex, expectedSourceSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Upstream PEX SHA-256 mismatch for {doc.FileName}: expected {expectedSourceSha256}, found {doc.Sha256Hex}.");
        }

        if (replacementsByStringIndex.Count == 0)
            return doc.RawBytes.ToArray();

        ValidateReplacements(doc, replacementsByStringIndex);
        return SpliceStringTable(doc, replacementsByStringIndex);
    }

    /// <summary>
    /// Writes a patched <c>.PEX</c> file to disk.
    /// </summary>
    public static void WritePatchedFile(
        PexDocument doc,
        IReadOnlyDictionary<int, string> replacementsByStringIndex,
        string outputPath,
        string? expectedSourceSha256 = null)
    {
        byte[] patched = BuildPatchedBytes(doc, replacementsByStringIndex, expectedSourceSha256);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllBytes(outputPath, patched);
    }

    #endregion

    #region Validation & Binary Splicing

    private static void ValidateReplacements(PexDocument doc, IReadOnlyDictionary<int, string> replacements)
    {
        foreach ((int index, string text) in replacements)
        {
            if (index < 0 || index >= doc.AnalyzedStrings.Count)
                throw new ArgumentOutOfRangeException(nameof(replacements), $"Invalid PEX string index {index}.");

            PexStringEntry entry = doc.AnalyzedStrings[index];
            if (entry.SafetyTier == PexSafetyTier.Tier3StructuralLocked && text != entry.Value)
                throw new InvalidOperationException($"Refusing to patch TIER_3_STRUCTURAL_LOCKED string #{index} ('{entry.Value}').");

            int utf8Len = Encoding.UTF8.GetByteCount(text);
            if (utf8Len > MaxPexUtf8Bytes)
                throw new InvalidOperationException($"PEX string #{index} exceeds {MaxPexUtf8Bytes} UTF-8 bytes ({utf8Len}).");
        }
    }

    private static byte[] SpliceStringTable(PexDocument doc, IReadOnlyDictionary<int, string> replacements)
    {
        using MemoryStream ms = new(doc.RawBytes.Length + 1024);
        ms.Write(doc.RawBytes, 0, doc.StringTableOffset);

        WriteU16(ms, checked((ushort)doc.RawStringTable.Count), doc.IsBigEndian);
        for (int i = 0; i < doc.RawStringTable.Count; i++)
        {
            string value = replacements.TryGetValue(i, out string? next) ? next : doc.RawStringTable[i];
            byte[] utf8 = Encoding.UTF8.GetBytes(value);
            WriteU16(ms, checked((ushort)utf8.Length), doc.IsBigEndian);
            ms.Write(utf8);
        }

        ms.Write(doc.RawBytes, doc.PostStringTableOffset, doc.RawBytes.Length - doc.PostStringTableOffset);
        return ms.ToArray();
    }

    private static void WriteU16(Stream stream, ushort value, bool bigEndian)
    {
        byte[] buf = new byte[2];
        if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(buf, value);
        else BinaryPrimitives.WriteUInt16LittleEndian(buf, value);
        stream.Write(buf);
    }

    #endregion
}
