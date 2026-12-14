using System.Buffers.Binary;

namespace STS2WorkshopUploader.Workshop;

internal sealed record GifDecodedFrame(byte[] RgbaPixels, double DelaySeconds);

internal sealed record GifDecodedImage(int Width, int Height, IReadOnlyList<GifDecodedFrame> Frames)
{
    public bool IsAnimated => Frames.Count > 1;
}

internal readonly record struct GifHeaderInfo(int Width, int Height, int FrameCount)
{
    public bool IsAnimated => FrameCount > 1;
}

internal static class GifImageDecoder
{
    public const int MaxDimension = 4096;
    public const int MaxFrames = 240;
    public const long MaxTotalPixelBytes = 64L * 1024L * 1024L;

    private const double DefaultFrameDelaySeconds = 0.10d;
    private const double MinimumFrameDelaySeconds = 0.02d;
    private const int MaxLzwTableSize = 4096;
    private const int MaxInspectFrames = 10_000;

    private static readonly int[] InterlaceStarts = [0, 4, 2, 1];
    private static readonly int[] InterlaceSteps = [8, 8, 4, 2];

    public static bool IsGif(ReadOnlySpan<byte> bytes)
    {
        return bytes.Length >= 6 &&
               bytes[0] == (byte)'G' &&
               bytes[1] == (byte)'I' &&
               bytes[2] == (byte)'F' &&
               bytes[3] == (byte)'8' &&
               (bytes[4] == (byte)'7' || bytes[4] == (byte)'9') &&
               bytes[5] == (byte)'a';
    }

    public static bool TryInspect(ReadOnlySpan<byte> bytes, out GifHeaderInfo info)
    {
        info = default;
        if (bytes.Length < 13 || !IsGif(bytes))
            return false;

        var width = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(6, 2));
        var height = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(8, 2));
        if (width == 0 || height == 0)
            return false;

        var packed = bytes[10];
        var offset = 13;
        if ((packed & 0x80) != 0)
        {
            var globalColorTableBytes = (1 << ((packed & 0x07) + 1)) * 3;
            if (offset + globalColorTableBytes > bytes.Length)
                return false;
            offset += globalColorTableBytes;
        }

        var frameCount = 0;
        while (offset < bytes.Length)
        {
            var introducer = bytes[offset++];
            if (introducer == 0x3B)
                break;
            if (introducer == 0x00)
                continue;

            if (introducer == 0x21)
            {
                if (offset >= bytes.Length)
                    break;
                offset++;
                if (!SkipSubBlocks(bytes, ref offset))
                    break;
            }
            else if (introducer == 0x2C)
            {
                if (offset + 9 > bytes.Length)
                    break;

                var imagePacked = bytes[offset + 8];
                offset += 9;

                if ((imagePacked & 0x80) != 0)
                {
                    var localColorTableBytes = (1 << ((imagePacked & 0x07) + 1)) * 3;
                    if (offset + localColorTableBytes > bytes.Length)
                        break;
                    offset += localColorTableBytes;
                }

                if (offset >= bytes.Length)
                    break;

                var minCodeSize = bytes[offset++];
                if (minCodeSize is < 2 or > 8 || offset >= bytes.Length)
                    break;

                var completed = SkipSubBlocks(bytes, ref offset);
                frameCount++;
                if (!completed || frameCount >= MaxInspectFrames)
                    break;
            }
            else
            {
                break;
            }
        }

        if (frameCount == 0)
            return false;

        info = new GifHeaderInfo(width, height, frameCount);
        return true;
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, out GifDecodedImage? decoded, int maxFrames = MaxFrames)
    {
        decoded = null;
        try
        {
            return TryDecodeCore(bytes, out decoded, maxFrames);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException or OverflowException)
        {
            decoded = null;
            return false;
        }
    }

    private static bool TryDecodeCore(ReadOnlySpan<byte> bytes, out GifDecodedImage? decoded, int maxFrames)
    {
        decoded = null;
        if (bytes.Length < 13 || !IsGif(bytes))
            return false;

        var effectiveMaxFrames = Math.Min(maxFrames, MaxFrames);
        if (effectiveMaxFrames <= 0)
            return false;

        int logicalWidth = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(6, 2));
        int logicalHeight = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(8, 2));
        if (logicalWidth <= 0 || logicalHeight <= 0 || logicalWidth > MaxDimension || logicalHeight > MaxDimension)
            return false;

        var frameByteSize = (long)logicalWidth * logicalHeight * 4L;
        if (frameByteSize <= 0 || frameByteSize > int.MaxValue)
            return false;

        var lsdPacked = bytes[10];
        var offset = 13;
        var globalColorTable = ReadOnlySpan<byte>.Empty;
        if ((lsdPacked & 0x80) != 0)
        {
            var globalColorTableBytes = (1 << ((lsdPacked & 0x07) + 1)) * 3;
            if (offset + globalColorTableBytes > bytes.Length)
                return false;

            globalColorTable = bytes.Slice(offset, globalColorTableBytes);
            offset += globalColorTableBytes;
        }

        var canvas = new byte[(int)frameByteSize];
        byte[]? previousCanvas = null;
        var lzwPrefix = new short[MaxLzwTableSize];
        var lzwSuffix = new byte[MaxLzwTableSize];
        var lzwStack = new byte[MaxLzwTableSize + 1];
        byte[]? indexBuffer = null;
        var frames = new List<GifDecodedFrame>();
        var totalDecodedBytes = 0L;

        var disposalMethod = 0;
        var hasTransparency = false;
        var transparentColorIndex = -1;
        var delaySeconds = DefaultFrameDelaySeconds;

        while (offset < bytes.Length)
        {
            var introducer = bytes[offset++];
            if (introducer == 0x3B)
                break;
            if (introducer == 0x00)
                continue;

            if (introducer == 0x21)
            {
                if (offset >= bytes.Length)
                    break;

                var label = bytes[offset++];
                if (label == 0xF9)
                {
                    if (offset >= bytes.Length)
                        break;

                    var blockSize = bytes[offset++];
                    if (blockSize == 0)
                        continue;
                    if (offset + blockSize > bytes.Length)
                        break;

                    if (blockSize >= 4)
                    {
                        var gcePacked = bytes[offset];
                        disposalMethod = (gcePacked >> 2) & 0x07;
                        hasTransparency = (gcePacked & 0x01) != 0;
                        var delayCs = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 1, 2));
                        var rawDelay = delayCs / 100.0d;
                        delaySeconds = rawDelay < MinimumFrameDelaySeconds ? DefaultFrameDelaySeconds : rawDelay;
                        transparentColorIndex = bytes[offset + 3];
                    }

                    offset += blockSize;
                    if (!SkipSubBlocks(bytes, ref offset))
                        break;
                }
                else
                {
                    if (!SkipSubBlocks(bytes, ref offset))
                        break;
                }
            }
            else if (introducer == 0x2C)
            {
                if (frames.Count >= effectiveMaxFrames ||
                    (frames.Count > 0 && totalDecodedBytes + frameByteSize > MaxTotalPixelBytes))
                    break;

                if (offset + 9 > bytes.Length)
                    break;

                int frameLeft = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset, 2));
                int frameTop = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 2, 2));
                int frameWidth = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 4, 2));
                int frameHeight = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset + 6, 2));
                var imagePacked = bytes[offset + 8];
                offset += 9;

                var colorTable = globalColorTable;
                if ((imagePacked & 0x80) != 0)
                {
                    var localColorTableBytes = (1 << ((imagePacked & 0x07) + 1)) * 3;
                    if (offset + localColorTableBytes > bytes.Length)
                        break;

                    colorTable = bytes.Slice(offset, localColorTableBytes);
                    offset += localColorTableBytes;
                }

                if (offset >= bytes.Length)
                    break;

                var minCodeSize = bytes[offset++];
                if (minCodeSize is < 2 or > 8)
                    break;

                if (frameWidth > MaxDimension || frameHeight > MaxDimension)
                    break;

                var expectedPixelsLong = (long)frameWidth * frameHeight;
                if (expectedPixelsLong > int.MaxValue)
                    break;

                var expectedPixels = (int)expectedPixelsLong;
                if (expectedPixels == 0)
                {
                    if (!SkipSubBlocks(bytes, ref offset))
                        break;

                    disposalMethod = 0;
                    hasTransparency = false;
                    transparentColorIndex = -1;
                    delaySeconds = DefaultFrameDelaySeconds;
                    continue;
                }

                if (indexBuffer == null || indexBuffer.Length < expectedPixels)
                    indexBuffer = new byte[expectedPixels];

                if (!TryDecodeLzw(
                        bytes,
                        ref offset,
                        minCodeSize,
                        indexBuffer.AsSpan(0, expectedPixels),
                        lzwPrefix,
                        lzwSuffix,
                        lzwStack,
                        out var decodedPixels))
                    break;

                if (disposalMethod == 3)
                {
                    previousCanvas ??= new byte[canvas.Length];
                    Buffer.BlockCopy(canvas, 0, previousCanvas, 0, canvas.Length);
                }

                var isInterlaced = (imagePacked & 0x40) != 0;
                CompositeFrame(
                    canvas,
                    logicalWidth,
                    logicalHeight,
                    indexBuffer.AsSpan(0, decodedPixels),
                    frameLeft,
                    frameTop,
                    frameWidth,
                    frameHeight,
                    isInterlaced,
                    colorTable,
                    hasTransparency,
                    transparentColorIndex);

                var snapshot = new byte[canvas.Length];
                Buffer.BlockCopy(canvas, 0, snapshot, 0, canvas.Length);
                frames.Add(new GifDecodedFrame(snapshot, delaySeconds));
                totalDecodedBytes += snapshot.Length;

                if (disposalMethod == 2)
                    ClearCanvasRect(canvas, logicalWidth, logicalHeight, frameLeft, frameTop, frameWidth, frameHeight);
                else if (disposalMethod == 3 && previousCanvas != null)
                    Buffer.BlockCopy(previousCanvas, 0, canvas, 0, canvas.Length);

                disposalMethod = 0;
                hasTransparency = false;
                transparentColorIndex = -1;
                delaySeconds = DefaultFrameDelaySeconds;
            }
            else
            {
                break;
            }
        }

        if (frames.Count == 0)
            return false;

        decoded = new GifDecodedImage(logicalWidth, logicalHeight, frames);
        return true;
    }

    private static bool TryDecodeLzw(
        ReadOnlySpan<byte> bytes,
        ref int offset,
        int minCodeSize,
        Span<byte> output,
        short[] prefix,
        byte[] suffix,
        byte[] pixelStack,
        out int decodedPixels)
    {
        decodedPixels = 0;

        var clearCode = 1 << minCodeSize;
        var eoiCode = clearCode + 1;
        var codeSize = minCodeSize + 1;
        var nextCode = eoiCode + 1;
        var prevCode = -1;
        byte firstChar = 0;

        for (var i = 0; i < clearCode; i++)
            suffix[i] = (byte)i;

        var reader = new GifSubBlockBitReader(bytes, offset);
        var pixelPos = 0;
        var sawEoi = false;

        while (reader.TryReadCode(codeSize, out var code))
        {
            if (code == clearCode)
            {
                codeSize = minCodeSize + 1;
                nextCode = eoiCode + 1;
                prevCode = -1;
                continue;
            }

            if (code == eoiCode)
            {
                sawEoi = true;
                break;
            }

            if (prevCode == -1)
            {
                if (code >= clearCode)
                {
                    reader.Finish(ref offset);
                    return false;
                }

                firstChar = (byte)code;
                if (pixelPos < output.Length)
                    output[pixelPos++] = firstChar;
                prevCode = code;

                if (pixelPos >= output.Length)
                    break;
                continue;
            }

            var inCode = code;
            var stackTop = 0;

            if (code == nextCode)
            {
                pixelStack[stackTop++] = firstChar;
                code = prevCode;
            }
            else if (code > nextCode)
            {
                reader.Finish(ref offset);
                return false;
            }

            while (code >= clearCode)
            {
                if (stackTop >= MaxLzwTableSize)
                {
                    reader.Finish(ref offset);
                    return false;
                }

                pixelStack[stackTop++] = suffix[code];
                code = prefix[code];
            }

            firstChar = suffix[code];
            pixelStack[stackTop++] = firstChar;

            while (stackTop > 0 && pixelPos < output.Length)
                output[pixelPos++] = pixelStack[--stackTop];

            if (nextCode < MaxLzwTableSize)
            {
                prefix[nextCode] = (short)prevCode;
                suffix[nextCode] = firstChar;
                nextCode++;

                if (nextCode == 1 << codeSize && codeSize < 12)
                    codeSize++;
            }

            prevCode = inCode;

            if (pixelPos >= output.Length)
                break;
        }

        reader.Finish(ref offset);
        decodedPixels = pixelPos;
        return pixelPos > 0 || sawEoi;
    }

    private static void CompositeFrame(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        ReadOnlySpan<byte> decodedIndices,
        int frameLeft,
        int frameTop,
        int frameWidth,
        int frameHeight,
        bool isInterlaced,
        ReadOnlySpan<byte> colorTable,
        bool hasTransparency,
        int transparentColorIndex)
    {
        if (!isInterlaced)
        {
            for (var localY = 0; localY < frameHeight; localY++)
            {
                var srcRowStart = localY * frameWidth;
                if (srcRowStart >= decodedIndices.Length)
                    break;

                BlitRow(
                    canvas,
                    canvasWidth,
                    canvasHeight,
                    decodedIndices,
                    srcRowStart,
                    frameLeft,
                    frameTop + localY,
                    frameWidth,
                    colorTable,
                    hasTransparency,
                    transparentColorIndex);
            }

            return;
        }

        var srcRow = 0;
        for (var pass = 0; pass < InterlaceStarts.Length; pass++)
        {
            var step = InterlaceSteps[pass];
            for (var localY = InterlaceStarts[pass]; localY < frameHeight; localY += step)
            {
                var srcRowStart = srcRow * frameWidth;
                if (srcRowStart >= decodedIndices.Length)
                    return;

                BlitRow(
                    canvas,
                    canvasWidth,
                    canvasHeight,
                    decodedIndices,
                    srcRowStart,
                    frameLeft,
                    frameTop + localY,
                    frameWidth,
                    colorTable,
                    hasTransparency,
                    transparentColorIndex);
                srcRow++;
            }
        }
    }

    private static void BlitRow(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        ReadOnlySpan<byte> decodedIndices,
        int srcRowStart,
        int frameLeft,
        int canvasY,
        int frameWidth,
        ReadOnlySpan<byte> colorTable,
        bool hasTransparency,
        int transparentColorIndex)
    {
        if ((uint)canvasY >= (uint)canvasHeight)
            return;

        var maxX = Math.Min(frameWidth, decodedIndices.Length - srcRowStart);
        var dstRowBase = canvasY * canvasWidth * 4;

        for (var localX = 0; localX < maxX; localX++)
        {
            var canvasX = frameLeft + localX;
            if ((uint)canvasX >= (uint)canvasWidth)
                continue;

            var colorIndex = decodedIndices[srcRowStart + localX];
            if (hasTransparency && colorIndex == transparentColorIndex)
                continue;

            var dstOffset = dstRowBase + canvasX * 4;
            var paletteOffset = colorIndex * 3;
            if (paletteOffset + 2 < colorTable.Length)
            {
                canvas[dstOffset] = colorTable[paletteOffset];
                canvas[dstOffset + 1] = colorTable[paletteOffset + 1];
                canvas[dstOffset + 2] = colorTable[paletteOffset + 2];
                canvas[dstOffset + 3] = 255;
            }
            else
            {
                canvas[dstOffset] = 0;
                canvas[dstOffset + 1] = 0;
                canvas[dstOffset + 2] = 0;
                canvas[dstOffset + 3] = 255;
            }
        }
    }

    private static void ClearCanvasRect(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        int rectLeft,
        int rectTop,
        int rectWidth,
        int rectHeight)
    {
        var minX = Math.Max(0, rectLeft);
        var minY = Math.Max(0, rectTop);
        var maxX = Math.Min(canvasWidth, rectLeft + rectWidth);
        var maxY = Math.Min(canvasHeight, rectTop + rectHeight);
        if (minX >= maxX || minY >= maxY)
            return;

        var clearBytesPerRow = (maxX - minX) * 4;
        for (var y = minY; y < maxY; y++)
            Array.Clear(canvas, (y * canvasWidth + minX) * 4, clearBytesPerRow);
    }

    private static bool SkipSubBlocks(ReadOnlySpan<byte> bytes, ref int offset)
    {
        while (offset < bytes.Length)
        {
            var blockSize = bytes[offset++];
            if (blockSize == 0)
                return true;

            if (offset + blockSize > bytes.Length)
            {
                offset = bytes.Length;
                return false;
            }

            offset += blockSize;
        }

        return false;
    }

    private ref struct GifSubBlockBitReader
    {
        private readonly ReadOnlySpan<byte> _data;
        private int _offset;
        private int _blockRemaining;
        private uint _bitBuffer;
        private int _bitCount;
        private bool _reachedTerminator;

        public GifSubBlockBitReader(ReadOnlySpan<byte> data, int offset)
        {
            _data = data;
            _offset = offset;
            _blockRemaining = 0;
            _bitBuffer = 0;
            _bitCount = 0;
            _reachedTerminator = false;
        }

        public bool TryReadCode(int codeSize, out int code)
        {
            while (_bitCount < codeSize)
            {
                if (_blockRemaining == 0)
                {
                    if (_reachedTerminator || _offset >= _data.Length)
                    {
                        code = 0;
                        return false;
                    }

                    var blockLength = _data[_offset++];
                    if (blockLength == 0)
                    {
                        _reachedTerminator = true;
                        code = 0;
                        return false;
                    }

                    var available = _data.Length - _offset;
                    if (available <= 0)
                    {
                        _reachedTerminator = true;
                        code = 0;
                        return false;
                    }

                    _blockRemaining = Math.Min(blockLength, available);
                }

                _bitBuffer |= (uint)_data[_offset++] << _bitCount;
                _bitCount += 8;
                _blockRemaining--;
            }

            code = (int)(_bitBuffer & ((1u << codeSize) - 1u));
            _bitBuffer >>= codeSize;
            _bitCount -= codeSize;
            return true;
        }

        public void Finish(ref int offset)
        {
            _offset += _blockRemaining;
            _blockRemaining = 0;

            while (!_reachedTerminator && _offset < _data.Length)
            {
                var blockLength = _data[_offset++];
                if (blockLength == 0)
                {
                    _reachedTerminator = true;
                    break;
                }

                if (_offset + blockLength > _data.Length)
                {
                    _offset = _data.Length;
                    break;
                }

                _offset += blockLength;
            }

            offset = _offset;
        }
    }
}
