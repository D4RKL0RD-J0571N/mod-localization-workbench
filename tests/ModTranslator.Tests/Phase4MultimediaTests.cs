using System.Buffers.Binary;
using System.Text;
using ModTranslator.Binary.Bethesda.Audio;
using Xunit;

namespace ModTranslator.Tests;

/// <summary>
/// Deterministic tests covering Phase 4B multimedia utilities:
/// .FUZ/.XWM/.WAV extraction, PCM waveform peak computation, WMAv2 xWMA header synthesis,
/// and loose + .BSA voice file resolution.
/// </summary>
public sealed class Phase4MultimediaTests
{
    [Fact]
    public void FuzAudioReader_ExtractsLipAndPcmWav_AndDecodesWithWaveformPeaks()
    {
        byte[] wav = BuildSyntheticPcmWav(sampleRate: 22050, channels: 1, durationMs: 500);
        byte[] fuz = WrapInFuzContainer(wav, lipBytes: [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08]);

        ParsedRiffAudio? parsed = FuzAudioReader.ExtractAudio(fuz);
        Assert.NotNull(parsed);
        Assert.Equal("FUZ", parsed!.OriginalKind);
        Assert.Equal("WAVE", parsed.RiffFormType);
        Assert.True(parsed.HasLipData);
        Assert.Equal(22050, parsed.SampleRate);
        Assert.Equal(1, parsed.Channels);
        Assert.InRange(parsed.DurationMs!.Value, 495, 505);

        bool ok = XwmaToWavTranscoder.TryDecodeToWav(fuz, out DecodedVoiceAudio? decoded, out string? error);
        Assert.True(ok, error);
        Assert.NotNull(decoded);
        Assert.Equal("PCM-Passthrough", decoded!.DecoderBackend);
        Assert.Equal(48, decoded.WaveformPeaks.Length);
        Assert.Contains(decoded.WaveformPeaks, p => p >= 0.8);
    }

    [Fact]
    public void FuzAudioReader_ParsesXwmaDpdsDuration_AndSynthesizesWmaAudio2Header()
    {
        // 44100 Hz, 1 channel, 16-bit => 88200 PCM bytes/sec; dpds final value 176400 => 2000 ms
        byte[] xwma = BuildSyntheticXwmaRiff(sampleRate: 44100, channels: 1, avgBytesPerSec: 6000, blockAlign: 2230, totalDecodedPcmBytes: 176400);

        ParsedRiffAudio? parsed = FuzAudioReader.ExtractAudio(xwma);
        Assert.NotNull(parsed);
        Assert.Equal("XWM", parsed!.OriginalKind);
        Assert.Equal("XWMA", parsed.RiffFormType);
        Assert.Equal((ushort)0x0161, parsed.FormatTag);
        Assert.Equal(2000, parsed.DurationMs);

        byte[] wfx = XwmaToWavTranscoder.BuildWmaWaveFormatEx(parsed);
        Assert.Equal(28, wfx.Length);
        Assert.Equal((ushort)10, BinaryPrimitives.ReadUInt16LittleEndian(wfx.AsSpan(16, 2)));
        Assert.Equal((ushort)0x001F, BinaryPrimitives.ReadUInt16LittleEndian(wfx.AsSpan(22, 2)));
    }

    [Fact]
    public void VoiceFileLocator_ResolvesLooseAndSyntheticBsaVoiceFiles_IgnoringTopicTruncation()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mt_voice_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            byte[] looseFuz = WrapInFuzContainer(BuildSyntheticPcmWav(22050, 1, 400), [0x10, 0x20]);
            string looseDir = Path.Combine(tempRoot, "sound", "voice", "SampleMod.esp", "FemaleYoungEager");
            Directory.CreateDirectory(looseDir);
            string looseFile = Path.Combine(looseDir, "SM_TruncatedQuest_SM_Topic_00000D62_1.fuz");
            File.WriteAllBytes(looseFile, looseFuz);

            byte[] bsaFuz = WrapInFuzContainer(BuildSyntheticPcmWav(22050, 1, 600), []);
            string bsaPath = Path.Combine(tempRoot, "SampleMod.bsa");
            WriteMinimalUncompressedBsa(
                bsaPath,
                folderName: @"sound\voice\SampleMod.esp\MaleNord",
                fileName: "SM_Quest_Topic_00001204_1.fuz",
                payload: bsaFuz);

            VoiceFileLocator locator = new();

            VoiceAssetMatch? looseMatch = locator.FindVoiceFile([tempRoot], "SampleMod.esp:000D62", subrecordIndex: 0, preferredVoiceType: "FemaleYoungEager");
            Assert.NotNull(looseMatch);
            Assert.Equal("loose", looseMatch!.SourceKind);
            Assert.Equal("FemaleYoungEager", looseMatch.VoiceTypeFolder);
            Assert.Equal(looseFuz.Length, VoiceFileLocator.ReadVoiceBytes(looseMatch).Length);

            VoiceAssetMatch? bsaMatch = locator.FindVoiceFile([tempRoot], "SampleMod.esp:001204", subrecordIndex: 0, preferredVoiceType: "MaleNord");
            Assert.NotNull(bsaMatch);
            Assert.Equal("bsa", bsaMatch!.SourceKind);
            Assert.Equal("SampleMod.bsa", bsaMatch.ArchiveName);
            byte[] extracted = VoiceFileLocator.ReadVoiceBytes(bsaMatch);
            Assert.Equal(bsaFuz.Length, extracted.Length);
            Assert.True(XwmaToWavTranscoder.TryDecodeToWav(extracted, out DecodedVoiceAudio? decoded, out _));
            Assert.InRange(decoded!.DurationMs, 595, 605);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static byte[] BuildSyntheticPcmWav(int sampleRate, int channels, int durationMs)
    {
        int totalSamples = (sampleRate * channels * durationMs) / 1000;
        byte[] pcm = new byte[totalSamples * 2];
        for (int i = 0; i < totalSamples; i++)
        {
            short val = (short)(Math.Sin(2.0 * Math.PI * 440.0 * i / sampleRate) * 20000);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), val);
        }
        return FuzAudioReader.BuildPcmWav(pcm, channels, sampleRate, 16);
    }

    private static byte[] WrapInFuzContainer(byte[] riffBytes, byte[] lipBytes)
    {
        byte[] fuz = new byte[12 + lipBytes.Length + riffBytes.Length];
        Encoding.ASCII.GetBytes("FUZE", fuz.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(fuz.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(fuz.AsSpan(8, 4), (uint)lipBytes.Length);
        lipBytes.CopyTo(fuz.AsSpan(12));
        riffBytes.CopyTo(fuz.AsSpan(12 + lipBytes.Length));
        return fuz;
    }

    private static byte[] BuildSyntheticXwmaRiff(int sampleRate, int channels, int avgBytesPerSec, int blockAlign, uint totalDecodedPcmBytes)
    {
        byte[] fmt = new byte[18];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0, 2), 0x0161);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2, 2), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4, 4), (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8, 4), (uint)avgBytesPerSec);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12, 2), (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14, 2), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(16, 2), 0);

        byte[] dpds = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(dpds, totalDecodedPcmBytes);
        byte[] data = new byte[blockAlign];

        int totalBody = 4 + (8 + fmt.Length) + (8 + dpds.Length) + (8 + data.Length);
        byte[] riff = new byte[8 + totalBody];
        int p = 0;
        Encoding.ASCII.GetBytes("RIFF", riff.AsSpan(p, 4)); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(riff.AsSpan(p, 4), totalBody); p += 4;
        Encoding.ASCII.GetBytes("XWMA", riff.AsSpan(p, 4)); p += 4;

        Encoding.ASCII.GetBytes("fmt ", riff.AsSpan(p, 4)); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(riff.AsSpan(p, 4), fmt.Length); p += 4;
        fmt.CopyTo(riff.AsSpan(p)); p += fmt.Length;

        Encoding.ASCII.GetBytes("dpds", riff.AsSpan(p, 4)); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(riff.AsSpan(p, 4), dpds.Length); p += 4;
        dpds.CopyTo(riff.AsSpan(p)); p += dpds.Length;

        Encoding.ASCII.GetBytes("data", riff.AsSpan(p, 4)); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(riff.AsSpan(p, 4), data.Length); p += 4;
        data.CopyTo(riff.AsSpan(p));
        return riff;
    }

    private static void WriteMinimalUncompressedBsa(string path, string folderName, string fileName, byte[] payload)
    {
        byte[] folderNameBytes = Encoding.UTF8.GetBytes(folderName + "\0");
        byte[] fileNameBytes = Encoding.UTF8.GetBytes(fileName + "\0");

        int headerSize = 36;
        int folderRecordSize = 16; // v104
        int folderBlockSize = 1 + folderNameBytes.Length + 16;
        uint dataOffset = (uint)(headerSize + folderRecordSize + folderBlockSize + fileNameBytes.Length);

        using FileStream fs = File.Create(path);
        using BinaryWriter bw = new(fs);
        bw.Write(Encoding.ASCII.GetBytes("BSA\0"));
        bw.Write(104u);                         // version
        bw.Write(36u);                          // offset
        bw.Write(0x03u);                        // flags: has dir names + has file names (uncompressed)
        bw.Write(1u);                           // folderCount
        bw.Write(1u);                           // fileCount
        bw.Write((uint)folderNameBytes.Length); // totalFolderNameLength
        bw.Write((uint)fileNameBytes.Length);   // totalFileNameLength
        bw.Write(0u);                           // fileFlags

        // Folder record (v104: 8 hash, 4 count, 4 offset)
        bw.Write(0ul);
        bw.Write(1u);
        bw.Write((uint)(headerSize + folderRecordSize));

        // File record block: 1 byte len + folderName\0 + 16-byte file record
        bw.Write((byte)folderNameBytes.Length);
        bw.Write(folderNameBytes);
        bw.Write(0ul);                          // file hash
        bw.Write((uint)payload.Length);         // size
        bw.Write(dataOffset);                   // payload offset

        // File names blob + file payload
        bw.Write(fileNameBytes);
        bw.Write(payload);
    }
}
