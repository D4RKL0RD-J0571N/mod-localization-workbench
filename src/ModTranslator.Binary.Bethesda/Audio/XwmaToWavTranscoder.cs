using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ModTranslator.Binary.Bethesda.Audio;

/// <summary>
/// Result of decoding a Bethesda <c>.FUZ</c>, <c>.XWM</c>, or <c>.WAV</c> voice file into browser-playable PCM <c>.WAV</c>.
/// </summary>
public sealed record DecodedVoiceAudio(
    byte[] WavBytes,
    ParsedRiffAudio Metadata,
    int DurationMs,
    double[] WaveformPeaks,
    string DecoderBackend);

/// <summary>
/// Clean-room decoder converting Bethesda <c>.FUZ</c>/<c>.XWM</c> (<c>RIFF/XWMA</c> WMAudio v2/v3) into standard 16-bit PCM <c>.WAV</c>
/// natively on Windows via Media Foundation (<c>CLSID_CWMADecMediaObject</c>) with zero external dependencies.
/// </summary>
public static class XwmaToWavTranscoder
{
    #region Public API

    /// <summary>
    /// Decodes raw <c>.FUZ</c>, <c>.XWM</c>, or <c>.WAV</c> bytes into browser-playable <c>RIFF/WAVE</c> bytes plus waveform peaks.
    /// </summary>
    public static bool TryDecodeToWav(ReadOnlySpan<byte> rawBytes, out DecodedVoiceAudio? decoded, out string? error)
    {
        decoded = null;
        error = null;

        ParsedRiffAudio? parsed = FuzAudioReader.ExtractAudio(rawBytes);
        if (parsed is null)
        {
            error = "Unrecognized audio container (expected .FUZ, .XWM, or .WAV).";
            return false;
        }

        // Fast-path: uncompressed PCM (0x0001) or IEEE Float (0x0003) WAVE plays directly in WebView2
        if (parsed.RiffFormType.Equals("WAVE", StringComparison.OrdinalIgnoreCase) && parsed.FormatTag is 1 or 3)
        {
            int dur = parsed.DurationMs ?? 0;
            decoded = new DecodedVoiceAudio(
                parsed.RawRiffBytes, parsed, dur,
                FuzAudioReader.ComputeWaveformPeaks(parsed.RawRiffBytes),
                "PCM-Passthrough");
            return true;
        }

        // Native Windows Media Foundation WMAv2/WMAv3 decoder (0x0161 / 0x0162) — zero external dependencies
        if (OperatingSystem.IsWindows() && parsed.FormatTag is 0x0161 or 0x0162)
        {
            if (TryDecodeViaMediaFoundation(parsed, out byte[]? pcmWav, out int actualDurMs, out string? mfErr))
            {
                decoded = new DecodedVoiceAudio(
                    pcmWav!, parsed, actualDurMs > 0 ? actualDurMs : (parsed.DurationMs ?? 0),
                    FuzAudioReader.ComputeWaveformPeaks(pcmWav!),
                    "Windows-MediaFoundation");
                return true;
            }

            if (TryDecodeViaFfmpegFallback(parsed.RawRiffBytes, out byte[]? ffWav))
            {
                ParsedRiffAudio? ffMeta = FuzAudioReader.ExtractAudio(ffWav);
                decoded = new DecodedVoiceAudio(
                    ffWav!, parsed, ffMeta?.DurationMs ?? (parsed.DurationMs ?? 0),
                    FuzAudioReader.ComputeWaveformPeaks(ffWav!),
                    "FFmpeg-Fallback");
                return true;
            }

            error = mfErr ?? "Windows Media Foundation could not decode the xWMA stream.";
            return false;
        }

        if (TryDecodeViaFfmpegFallback(parsed.RawRiffBytes, out byte[]? fallbackWav))
        {
            ParsedRiffAudio? ffMeta = FuzAudioReader.ExtractAudio(fallbackWav);
            decoded = new DecodedVoiceAudio(
                fallbackWav!, parsed, ffMeta?.DurationMs ?? (parsed.DurationMs ?? 0),
                FuzAudioReader.ComputeWaveformPeaks(fallbackWav!),
                "FFmpeg-Fallback");
            return true;
        }

        error = $"Unsupported audio format tag 0x{parsed.FormatTag:X4} ({parsed.RiffFormType}).";
        return false;
    }

    #endregion

    #region Windows Media Foundation Native Decoder

    private static readonly Guid ClsidWmAudioDecoder = new("2eeb4adf-4578-4d10-bca7-bb955f56320a");
    private static readonly Guid IidImfTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");
    private static readonly Guid MfMtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MfAudioFormatPcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid MfMtAudioNumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MfMtAudioSamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MfMtAudioBitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    private const uint MfVersion = 0x00020070;
    private const uint MfStartupLite = 1;
    private const uint ClsctxInprocServer = 1;
    private const int MfETransformNeedMoreInput = unchecked((int)0xC00D6D72);
    private const int MfENoMoreTypes = unchecked((int)0xC00D36B9);
    private const int MftMessageCommandDrain = 0x1;
    private const int MftMessageNotifyBeginStreaming = 0x10000000;

    private static bool TryDecodeViaMediaFoundation(ParsedRiffAudio audio, out byte[]? wavBytes, out int actualDurationMs, out string? error)
    {
        wavBytes = null;
        actualDurationMs = 0;
        error = null;

        int hrStart = MFStartup(MfVersion, MfStartupLite);
        if (hrStart < 0)
        {
            error = $"MFStartup failed (0x{hrStart:X8}).";
            return false;
        }

        IMFTransform? mft = null;
        IMFMediaType? inputType = null;
        IMFMediaType? outputType = null;
        try
        {
            Guid clsid = ClsidWmAudioDecoder;
            Guid iid = IidImfTransform;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsctxInprocServer, ref iid, out object obj);
            if (hr < 0 || obj is not IMFTransform transform)
            {
                error = $"Could not instantiate Windows WMAudio Decoder MFT (0x{hr:X8}).";
                return false;
            }
            mft = transform;

            byte[] wfx = BuildWmaWaveFormatEx(audio);
            hr = MFCreateMediaType(out inputType);
            if (hr < 0) { error = $"MFCreateMediaType failed (0x{hr:X8})."; return false; }

            hr = MFInitMediaTypeFromWaveFormatEx(inputType, wfx, (uint)wfx.Length);
            if (hr < 0) { error = $"MFInitMediaTypeFromWaveFormatEx failed (0x{hr:X8})."; return false; }

            hr = mft.SetInputType(0, inputType, 0);
            if (hr < 0) { error = $"WMA MFT SetInputType failed (0x{hr:X8})."; return false; }

            outputType = SelectPcmOutputType(mft, out int outChannels, out int outSampleRate, out int outBits);
            if (outputType is null)
            {
                error = "WMA MFT did not expose a 16-bit PCM output media type.";
                return false;
            }

            hr = mft.SetOutputType(0, outputType, 0);
            if (hr < 0) { error = $"WMA MFT SetOutputType failed (0x{hr:X8})."; return false; }

            _ = mft.ProcessMessage(MftMessageNotifyBeginStreaming, IntPtr.Zero);
            byte[] pcmData = PumpTransformPackets(mft, audio.DataChunk, Math.Max(1, audio.BlockAlign));
            if (pcmData.Length == 0)
            {
                error = "WMA MFT produced zero PCM samples.";
                return false;
            }

            wavBytes = FuzAudioReader.BuildPcmWav(pcmData, outChannels, outSampleRate, outBits);
            double bytesPerSec = outChannels * outSampleRate * (outBits / 8.0);
            actualDurationMs = bytesPerSec > 0 ? checked((int)Math.Round(pcmData.Length * 1000.0 / bytesPerSec)) : 0;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Media Foundation xWMA decode error: {ex.Message}";
            return false;
        }
        finally
        {
            ReleaseCom(outputType);
            ReleaseCom(inputType);
            ReleaseCom(mft);
            _ = MFShutdown();
        }
    }

    /// <summary>
    /// Synthesizes the standard 28-byte <c>WMAUDIO2WAVEFORMAT</c> (0x0161) or 36-byte <c>WMAUDIO3WAVEFORMAT</c> (0x0162)
    /// header expected by Windows' WMA decoder when xWMA omits the codec extra bytes (<c>cbSize = 0</c>).
    /// </summary>
    internal static byte[] BuildWmaWaveFormatEx(ParsedRiffAudio audio)
    {
        if (audio.RawFmtChunk.Length >= 28)
            return audio.RawFmtChunk;

        int extraSize = audio.FormatTag == 0x0162 ? 18 : 10;
        byte[] wfx = new byte[18 + extraSize];
        int copyLen = Math.Min(16, audio.RawFmtChunk.Length);
        Array.Copy(audio.RawFmtChunk, 0, wfx, 0, copyLen);
        BinaryPrimitives.WriteUInt16LittleEndian(wfx.AsSpan(16, 2), (ushort)extraSize);

        if (audio.FormatTag == 0x0161)
        {
            // WMAUDIO2WAVEFORMAT: dwSamplesPerBlock (4), wEncodeOptions (2 = 0x001F for xWMA), dwSuperBlockAlign (4)
            BinaryPrimitives.WriteUInt32LittleEndian(wfx.AsSpan(18, 4), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(wfx.AsSpan(22, 2), 0x001F);
            BinaryPrimitives.WriteUInt32LittleEndian(wfx.AsSpan(24, 4), 0);
        }
        else if (audio.FormatTag == 0x0162)
        {
            // WMAUDIO3WAVEFORMAT: wValidBitsPerSample (2), dwChannelMask (4), dwReserved1 (4), dwReserved2 (4), wEncodeOptions (2), wAdvancedEncodeOpt (2)
            BinaryPrimitives.WriteUInt16LittleEndian(wfx.AsSpan(18, 2), (ushort)Math.Max(16, audio.BitsPerSample));
            BinaryPrimitives.WriteUInt32LittleEndian(wfx.AsSpan(20, 4), audio.Channels == 1 ? 4u : 3u);
            BinaryPrimitives.WriteUInt16LittleEndian(wfx.AsSpan(32, 2), 0x00E0);
        }

        return wfx;
    }

    private static IMFMediaType? SelectPcmOutputType(IMFTransform mft, out int channels, out int sampleRate, out int bitsPerSample)
    {
        channels = 1;
        sampleRate = 44100;
        bitsPerSample = 16;

        IMFMediaType? fallback = null;
        for (uint i = 0; i < 32; i++)
        {
            int hr = mft.GetOutputAvailableType(0, i, out IMFMediaType candidate);
            if (hr == MfENoMoreTypes || hr < 0 || candidate is null)
                break;

            Guid sub = MfMtSubtype;
            if (candidate.GetGUID(ref sub, out Guid subtype) >= 0 && subtype == MfAudioFormatPcm)
            {
                Guid chKey = MfMtAudioNumChannels;
                Guid srKey = MfMtAudioSamplesPerSecond;
                Guid bpsKey = MfMtAudioBitsPerSample;
                _ = candidate.GetUINT32(ref chKey, out uint ch);
                _ = candidate.GetUINT32(ref srKey, out uint sr);
                _ = candidate.GetUINT32(ref bpsKey, out uint bps);
                if (bps == 16)
                {
                    ReleaseCom(fallback);
                    channels = (int)Math.Max(1, ch);
                    sampleRate = (int)Math.Max(8000, sr);
                    bitsPerSample = 16;
                    return candidate;
                }

                if (fallback is null)
                {
                    fallback = candidate;
                    channels = (int)Math.Max(1, ch);
                    sampleRate = (int)Math.Max(8000, sr);
                    bitsPerSample = (int)Math.Max(16, bps);
                    continue;
                }
            }

            ReleaseCom(candidate);
        }

        return fallback;
    }

    private static byte[] PumpTransformPackets(IMFTransform mft, byte[] data, int packetSize)
    {
        _ = mft.GetOutputStreamInfo(0, out MFT_OUTPUT_STREAM_INFO outInfo);
        uint outBufSize = Math.Max(65536u, outInfo.cbSize);
        using MemoryStream pcm = new(data.Length * 4);

        for (int offset = 0; offset < data.Length; offset += packetSize)
        {
            int len = Math.Min(packetSize, data.Length - offset);
            IMFSample? sample = CreateInputSample(data, offset, len);
            if (sample is null) continue;
            try
            {
                int hrIn = mft.ProcessInput(0, sample, 0);
                if (hrIn < 0)
                {
                    DrainOutput(mft, outBufSize, pcm);
                    _ = mft.ProcessInput(0, sample, 0);
                }
                DrainOutput(mft, outBufSize, pcm);
            }
            finally
            {
                ReleaseCom(sample);
            }
        }

        _ = mft.ProcessMessage(MftMessageCommandDrain, IntPtr.Zero);
        DrainOutput(mft, outBufSize, pcm);
        return pcm.ToArray();
    }

    private static IMFSample? CreateInputSample(byte[] src, int offset, int len)
    {
        if (MFCreateSample(out IMFSample sample) < 0 || MFCreateMemoryBuffer((uint)len, out IMFMediaBuffer buf) < 0)
        {
            ReleaseCom(sample);
            return null;
        }

        try
        {
            if (buf.Lock(out IntPtr ptr, out _, out _) >= 0)
            {
                Marshal.Copy(src, offset, ptr, len);
                _ = buf.Unlock();
                _ = buf.SetCurrentLength((uint)len);
                _ = sample.AddBuffer(buf);
                return sample;
            }
            ReleaseCom(sample);
            return null;
        }
        finally
        {
            ReleaseCom(buf);
        }
    }

    private static void DrainOutput(IMFTransform mft, uint bufferSize, MemoryStream pcm)
    {
        for (int guard = 0; guard < 1024; guard++)
        {
            if (MFCreateSample(out IMFSample outSample) < 0 || MFCreateMemoryBuffer(bufferSize, out IMFMediaBuffer outBuf) < 0)
            {
                ReleaseCom(outSample);
                break;
            }

            _ = outSample.AddBuffer(outBuf);
            MFT_OUTPUT_DATA_BUFFER[] buffers = [new MFT_OUTPUT_DATA_BUFFER { dwStreamID = 0, pSample = outSample }];
            try
            {
                int hr = mft.ProcessOutput(0, 1, buffers, out _);
                if (hr == MfETransformNeedMoreInput || hr < 0)
                    break;

                if (outSample.ConvertToContiguousBuffer(out IMFMediaBuffer contiguous) >= 0 && contiguous is not null)
                {
                    try
                    {
                        if (contiguous.Lock(out IntPtr ptr, out _, out uint curLen) >= 0 && curLen > 0)
                        {
                            byte[] chunk = new byte[curLen];
                            Marshal.Copy(ptr, chunk, 0, (int)curLen);
                            pcm.Write(chunk, 0, chunk.Length);
                            _ = contiguous.Unlock();
                        }
                    }
                    finally { ReleaseCom(contiguous); }
                }
            }
            finally
            {
                ReleaseCom(buffers[0].pEvents);
                ReleaseCom(outBuf);
                ReleaseCom(outSample);
            }
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (OperatingSystem.IsWindows() && obj is not null && Marshal.IsComObject(obj))
            Marshal.ReleaseComObject(obj);
    }

    #endregion

    #region Optional FFmpeg Fallback

    private static bool TryDecodeViaFfmpegFallback(byte[] riffBytes, out byte[]? wavBytes)
    {
        wavBytes = null;
        string tempIn = Path.Combine(Path.GetTempPath(), $"mt_voice_{Guid.NewGuid():N}.xwm");
        string tempOut = Path.Combine(Path.GetTempPath(), $"mt_voice_{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(tempIn, riffBytes);
            using Process? proc = Process.Start(new ProcessStartInfo("ffmpeg", $"-y -loglevel error -i \"{tempIn}\" -acodec pcm_s16le \"{tempOut}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            });
            if (proc is null || !proc.WaitForExit(15_000) || proc.ExitCode != 0 || !File.Exists(tempOut))
                return false;

            wavBytes = File.ReadAllBytes(tempOut);
            return wavBytes.Length > 44;
        }
        catch { return false; }
        finally
        {
            try { if (File.Exists(tempIn)) File.Delete(tempIn); } catch { }
            try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
        }
    }

    #endregion

    #region Media Foundation P/Invoke & COM Interfaces

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

    [DllImport("mfplat.dll")]
    private static extern int MFInitMediaTypeFromWaveFormatEx(IMFMediaType pMFType, [In] byte[] pWaveFormat, uint cbBufSize);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateSample(out IMFSample ppIMFSample);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IMFMediaBuffer ppBuffer);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_INPUT_STREAM_INFO
    {
        public long hnsMaxLatency;
        public uint dwFlags;
        public uint cbSize;
        public uint cbMaxLookahead;
        public uint cbAlignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_OUTPUT_STREAM_INFO
    {
        public uint dwFlags;
        public uint cbSize;
        public uint cbAlignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_OUTPUT_DATA_BUFFER
    {
        public uint dwStreamID;
        public IMFSample? pSample;
        public uint dwStatus;
        [MarshalAs(UnmanagedType.IUnknown)]
        public object? pEvents;
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        [PreserveSig] int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] int GetUnknown(ref Guid guidKey, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] int SetItem(ref Guid guidKey, IntPtr value);
        [PreserveSig] int DeleteItem(ref Guid guidKey);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] int SetGUID(ref Guid guidKey, ref Guid guidValue);
        [PreserveSig] int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint pcItems);
        [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] int CopyAllItems(IMFAttributes pDest);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType : IMFAttributes
    {
        [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem(ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
        [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample : IMFAttributes
    {
        [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem(ref Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
        [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);

        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
    }

    [ComImport, Guid("bf94c121-5b05-4e6f-8000-ba598961414d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFTransform
    {
        [PreserveSig] int GetStreamLimits(out uint pdwInputMinimum, out uint pdwInputMaximum, out uint pdwOutputMinimum, out uint pdwOutputMaximum);
        [PreserveSig] int GetStreamCount(out uint pcInputStreams, out uint pcOutputStreams);
        [PreserveSig] int GetStreamIDs(uint dwInputIDArraySize, [Out] uint[] pdwInputIDs, uint dwOutputIDArraySize, [Out] uint[] pdwOutputIDs);
        [PreserveSig] int GetInputStreamInfo(uint dwInputStreamID, out MFT_INPUT_STREAM_INFO pStreamInfo);
        [PreserveSig] int GetOutputStreamInfo(uint dwOutputStreamID, out MFT_OUTPUT_STREAM_INFO pStreamInfo);
        [PreserveSig] int GetAttributes(out IMFAttributes pAttributes);
        [PreserveSig] int GetInputStreamAttributes(uint dwInputStreamID, out IMFAttributes pAttributes);
        [PreserveSig] int GetOutputStreamAttributes(uint dwOutputStreamID, out IMFAttributes pAttributes);
        [PreserveSig] int DeleteInputStream(uint dwStreamID);
        [PreserveSig] int AddInputStreams(uint cStreams, [In] uint[] adwStreamIDs);
        [PreserveSig] int GetInputAvailableType(uint dwInputStreamID, uint dwTypeIndex, out IMFMediaType ppType);
        [PreserveSig] int GetOutputAvailableType(uint dwOutputStreamID, uint dwTypeIndex, out IMFMediaType ppType);
        [PreserveSig] int SetInputType(uint dwInputStreamID, IMFMediaType? pType, uint dwFlags);
        [PreserveSig] int SetOutputType(uint dwOutputStreamID, IMFMediaType? pType, uint dwFlags);
        [PreserveSig] int GetInputCurrentType(uint dwInputStreamID, out IMFMediaType ppType);
        [PreserveSig] int GetOutputCurrentType(uint dwOutputStreamID, out IMFMediaType ppType);
        [PreserveSig] int GetInputStatus(uint dwInputStreamID, out uint pdwFlags);
        [PreserveSig] int GetOutputStatus(out uint pdwFlags);
        [PreserveSig] int SetOutputBounds(long hnsLowerBound, long hnsUpperBound);
        [PreserveSig] int ProcessEvent(uint dwInputStreamID, [MarshalAs(UnmanagedType.IUnknown)] object pEvent);
        [PreserveSig] int ProcessMessage(int eMessage, IntPtr ulParam);
        [PreserveSig] int ProcessInput(uint dwInputStreamID, IMFSample pSample, uint dwFlags);
        [PreserveSig] int ProcessOutput(uint dwFlags, uint cOutputBufferCount, [In, Out, MarshalAs(UnmanagedType.LPArray)] MFT_OUTPUT_DATA_BUFFER[] pOutputSamples, out uint pdwStatus);
    }

    #endregion
}
