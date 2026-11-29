using System.Buffers.Binary;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Audio;

/// <summary>
/// Parsed audio container metadata extracted from a <c>.FUZ</c>, <c>.XWM</c>, or <c>.WAV</c> voice file.
/// </summary>
public sealed record ParsedRiffAudio(
    string OriginalKind,
    string RiffFormType,
    ushort FormatTag,
    int Channels,
    int SampleRate,
    int AvgBytesPerSec,
    int BlockAlign,
    int BitsPerSample,
    byte[] RawFmtChunk,
    byte[] DataChunk,
    int? DurationMs,
    bool HasLipData,
    byte[] RawRiffBytes);

/// <summary>
/// Clean-room reader for Bethesda <c>.FUZ</c> voice containers (LIP + embedded RIFF/xWMA or WAVE audio),
/// standalone <c>.XWM</c>, and standard <c>.WAV</c> files, plus PCM WAV assembly and waveform peak analysis.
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
    /// Computes embedded audio duration in milliseconds from <c>.FUZ</c>, <c>.XWM</c>, or <c>.WAV</c> bytes.
    /// </summary>
    public static int? ReadDurationMs(ReadOnlySpan<byte> audioBytes) => ExtractAudio(audioBytes)?.DurationMs;

    /// <summary>
    /// Strips any <c>FUZE</c> + <c>.LIP</c> header and parses the underlying <c>RIFF</c> (<c>XWMA</c> or <c>WAVE</c>) payload.
    /// </summary>
    public static ParsedRiffAudio? ExtractAudio(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.Length < 12)
            return null;

        bool isFuz = Encoding.ASCII.GetString(rawBytes[..4]) == "FUZE";
        bool hasLip = false;
        ReadOnlySpan<byte> riff = rawBytes;

        if (isFuz)
        {
            uint lipSize = BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.Slice(8, 4));
            hasLip = lipSize > 0;
            int riffStart = checked(12 + (int)lipSize);
            if (riffStart + 12 > rawBytes.Length)
                return null;
            riff = rawBytes[riffStart..];
        }

        if (riff.Length < 12 || Encoding.ASCII.GetString(riff[..4]) != "RIFF")
            return null;

        string formType = Encoding.ASCII.GetString(riff.Slice(8, 4));
        string originalKind = isFuz ? "FUZ" : (formType.Equals("XWMA", StringComparison.OrdinalIgnoreCase) ? "XWM" : "WAV");
        return ParseRiffPayload(riff, originalKind, formType, hasLip);
    }

    /// <summary>
    /// Wraps raw interleaved PCM samples in a standard browser-playable <c>RIFF/WAVE</c> header.
    /// </summary>
    public static byte[] BuildPcmWav(ReadOnlySpan<byte> pcmBytes, int channels, int sampleRate, int bitsPerSample = 16)
    {
        short blockAlign = checked((short)(channels * (bitsPerSample / 8)));
        int byteRate = checked(sampleRate * blockAlign);
        byte[] wav = new byte[44 + pcmBytes.Length];

        Encoding.ASCII.GetBytes("RIFF", wav.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + pcmBytes.Length);
        Encoding.ASCII.GetBytes("WAVE", wav.AsSpan(8, 4));
        Encoding.ASCII.GetBytes("fmt ", wav.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20, 2), 1); // WAVE_FORMAT_PCM
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22, 2), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), byteRate);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32, 2), (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34, 2), (ushort)bitsPerSample);
        Encoding.ASCII.GetBytes("data", wav.AsSpan(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), pcmBytes.Length);
        pcmBytes.CopyTo(wav.AsSpan(44));
        return wav;
    }

    /// <summary>
    /// Computes normalized peak amplitudes (<c>0.05..1.0</c>) from a 16-bit PCM <c>RIFF/WAVE</c> buffer for UI waveform rendering.
    /// </summary>
    public static double[] ComputeWaveformPeaks(ReadOnlySpan<byte> wavBytes, int bucketCount = 48)
    {
        bucketCount = Math.Clamp(bucketCount, 8, 128);
        ParsedRiffAudio? parsed = ExtractAudio(wavBytes);
        if (parsed is null || parsed.FormatTag != 1 || parsed.BitsPerSample != 16 || parsed.DataChunk.Length < 4)
            return Enumerable.Repeat(0.25, bucketCount).ToArray();

        int sampleCount = parsed.DataChunk.Length / 2;
        int samplesPerBucket = Math.Max(1, sampleCount / bucketCount);
        double[] peaks = new double[bucketCount];
        double globalMax = 0.001;

        for (int b = 0; b < bucketCount; b++)
        {
            int start = b * samplesPerBucket;
            int end = Math.Min(sampleCount, start + samplesPerBucket);
            int maxAbs = 0;
            for (int i = start; i < end; i++)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(parsed.DataChunk.AsSpan(i * 2, 2));
                int abs = sample == short.MinValue ? 32768 : Math.Abs(sample);
                if (abs > maxAbs) maxAbs = abs;
            }

            double norm = maxAbs / 32768.0;
            peaks[b] = norm;
            if (norm > globalMax) globalMax = norm;
        }

        for (int b = 0; b < bucketCount; b++)
            peaks[b] = Math.Round(Math.Clamp(peaks[b] / globalMax, 0.08, 1.0), 3);

        return peaks;
    }

    #endregion

    #region RIFF / xWMA Chunk Scanner

    private static ParsedRiffAudio? ParseRiffPayload(ReadOnlySpan<byte> riff, string originalKind, string formType, bool hasLip)
    {
        ushort formatTag = 0;
        int channels = 0;
        int sampleRate = 0;
        int avgBytesPerSec = 0;
        int blockAlign = 0;
        int bitsPerSample = 16;
        byte[] rawFmt = [];
        byte[] dataChunk = [];
        uint lastDpdsBytes = 0;

        int pos = 12;
        while (pos + 8 <= riff.Length)
        {
            string chunkId = Encoding.ASCII.GetString(riff.Slice(pos, 4));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(riff.Slice(pos + 4, 4));
            pos += 8;
            int safeSize = (int)Math.Min(chunkSize, (uint)Math.Max(0, riff.Length - pos));

            if (chunkId == "fmt " && safeSize >= 16)
            {
                ReadOnlySpan<byte> fmt = riff.Slice(pos, safeSize);
                rawFmt = fmt.ToArray();
                formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(0, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(2, 2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt.Slice(4, 4));
                avgBytesPerSec = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt.Slice(8, 4));
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(12, 2));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(14, 2));
            }
            else if (chunkId == "dpds" && safeSize >= 4)
            {
                int lastEntryOffset = pos + (safeSize - (safeSize % 4)) - 4;
                lastDpdsBytes = BinaryPrimitives.ReadUInt32LittleEndian(riff.Slice(lastEntryOffset, 4));
            }
            else if (chunkId == "data" && safeSize > 0)
            {
                dataChunk = riff.Slice(pos, safeSize).ToArray();
            }

            pos += safeSize + (safeSize & 1);
        }

        int? durationMs = ComputeDurationMs(sampleRate, channels, bitsPerSample, avgBytesPerSec, dataChunk.Length, lastDpdsBytes);
        return new ParsedRiffAudio(
            originalKind, formType, formatTag, channels, sampleRate, avgBytesPerSec,
            blockAlign, bitsPerSample, rawFmt, dataChunk, durationMs, hasLip, riff.ToArray());
    }

    private static int? ComputeDurationMs(int sampleRate, int channels, int bitsPerSample, int avgBytesPerSec, int dataSize, uint lastDpdsBytes)
    {
        if (lastDpdsBytes > 0 && sampleRate > 0 && channels > 0 && bitsPerSample > 0)
        {
            double pcmBytesPerSec = sampleRate * channels * (bitsPerSample / 8.0);
            if (pcmBytesPerSec > 0)
                return checked((int)Math.Round(lastDpdsBytes * 1000.0 / pcmBytesPerSec));
        }

        if (avgBytesPerSec > 0 && dataSize > 0)
            return checked((int)Math.Round(dataSize * 1000.0 / avgBytesPerSec));

        return null;
    }

    #endregion
}
