using System.Buffers.Binary;

namespace ModTranslator.Binary.Bethesda.Archives;

/// <summary>
/// Clean-room LZ4 Frame (<c>0x184D2204</c>) and LZ4 raw block decoder implemented from the public LZ4 specification
/// for Skyrim SE <c>.BSA</c> v105 compressed archive entries.
/// </summary>
public static class Lz4FrameDecoder
{
    private const uint FrameMagic = 0x184D2204;

    #region Public Decode API

    /// <summary>
    /// Decompresses an LZ4 Frame buffer into a new byte array of <paramref name="expectedSize"/> bytes.
    /// </summary>
    public static byte[] DecompressFrame(ReadOnlySpan<byte> input, int expectedSize)
    {
        if (input.Length < 7 || BinaryPrimitives.ReadUInt32LittleEndian(input[..4]) != FrameMagic)
            throw new InvalidDataException("Invalid LZ4 frame magic.");

        int pos = SkipFrameHeader(input);
        byte[] output = new byte[expectedSize];
        int outPos = 0;

        while (pos + 4 <= input.Length)
        {
            uint blockHeader = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(pos, 4));
            pos += 4;
            if (blockHeader == 0)
                break;

            bool isUncompressed = (blockHeader & 0x80000000) != 0;
            int blockSize = (int)(blockHeader & 0x7FFFFFFF);
            if (pos + blockSize > input.Length)
                throw new InvalidDataException("Truncated LZ4 block payload.");

            ReadOnlySpan<byte> block = input.Slice(pos, blockSize);
            pos += blockSize;

            if (isUncompressed)
            {
                block.CopyTo(output.AsSpan(outPos));
                outPos += block.Length;
            }
            else
            {
                outPos += DecompressBlock(block, output.AsSpan(outPos));
            }
        }

        return output;
    }

    #endregion

    #region Private LZ4 Block & Header Helpers

    private static int SkipFrameHeader(ReadOnlySpan<byte> input)
    {
        byte flg = input[4];
        int pos = 6; // magic(4) + FLG(1) + BD(1)
        if ((flg & 0x08) != 0) pos += 8; // Content Size
        if ((flg & 0x01) != 0) pos += 4; // Dictionary ID
        pos += 1; // Header Checksum
        return pos;
    }

    private static int DecompressBlock(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int s = 0;
        int d = 0;

        while (s < src.Length)
        {
            byte token = src[s++];
            int literalLen = ReadExtendedLength(src, ref s, token >> 4);
            src.Slice(s, literalLen).CopyTo(dst[d..]);
            s += literalLen;
            d += literalLen;

            if (s >= src.Length)
                break;

            ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(src.Slice(s, 2));
            s += 2;
            int matchLen = ReadExtendedLength(src, ref s, token & 0x0F) + 4;
            CopyMatchOverlap(dst, d, offset, matchLen);
            d += matchLen;
        }

        return d;
    }

    private static int ReadExtendedLength(ReadOnlySpan<byte> src, ref int pos, int baseLen)
    {
        int total = baseLen;
        if (baseLen != 15)
            return total;

        byte next;
        do
        {
            next = src[pos++];
            total += next;
        }
        while (next == 255);

        return total;
    }

    private static void CopyMatchOverlap(Span<byte> dst, int dstPos, int offset, int matchLen)
    {
        int srcPos = dstPos - offset;
        for (int i = 0; i < matchLen; i++)
            dst[dstPos + i] = dst[srcPos + i];
    }

    #endregion
}
