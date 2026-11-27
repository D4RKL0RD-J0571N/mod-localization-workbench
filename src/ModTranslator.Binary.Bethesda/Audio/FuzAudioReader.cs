using System.Buffers.Binary;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Audio;

/// <summary>
/// Clean-room reader for Bethesda <c>.FUZ</c> voice containers (LIP + embedded RIFF/xWMA audio duration).
/// </summary>
public static class FuzAudioReader
{
    #region Public API

    /// <summary>
    /// Computes embedded audio duration in milliseconds from a <c>.FUZ</c> file, or <c>null</c> if unavailable.
    /// </summary>
    public static int? ReadDurationMs(string fuzPath)
    {
        if (!File.Exists(fuzPath))
            return null;

        byte[] bytes = File.ReadAllBytes(fuzPath);
        return ReadDurationMs(bytes);
    }

    /// <summary>
    /// Computes embedded audio duration in milliseconds from <c>.FUZ</c> bytes.
    /// </summary>
    public static int? ReadDurationMs(ReadOnlySpan<byte> fuzBytes)
    {
        if (fuzBytes.Length < 12 || Encoding.ASCII.GetString(fuzBytes[..4]) != "FUZE")
            return null;

        uint lipSize = BinaryPrimitives.ReadUInt32LittleEndian(fuzBytes.Slice(8, 4));
        int riffStart = checked(12 + (int)lipSize);
        if (riffStart + 12 > fuzBytes.Length)
            return null;

        return ParseRiffDurationMs(fuzBytes[riffStart..]);
    }

    #endregion

    #region RIFF / xWMA Chunk Scanner

    private static int? ParseRiffDurationMs(ReadOnlySpan<byte> riff)
    {
        if (Encoding.ASCII.GetString(riff[..4]) != "RIFF")
            return null;

        uint avgBytesPerSec = 0;
        uint dataSize = 0;
        int pos = 12;

        while (pos + 8 <= riff.Length)
        {
            string chunkId = Encoding.ASCII.GetString(riff.Slice(pos, 4));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(riff.Slice(pos + 4, 4));
            pos += 8;

            if (chunkId == "fmt " && chunkSize >= 12 && pos + 12 <= riff.Length)
                avgBytesPerSec = BinaryPrimitives.ReadUInt32LittleEndian(riff.Slice(pos + 8, 4));
            else if (chunkId == "data")
                dataSize = chunkSize;

            pos += checked((int)chunkSize) + (int)(chunkSize & 1);
        }

        if (avgBytesPerSec == 0 || dataSize == 0)
            return null;

        return checked((int)Math.Round(dataSize * 1000.0 / avgBytesPerSec));
    }

    #endregion
}
