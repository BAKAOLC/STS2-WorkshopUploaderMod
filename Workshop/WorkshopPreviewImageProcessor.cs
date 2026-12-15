using System.Buffers.Binary;
using Godot;

namespace STS2WorkshopUploader.Workshop;

internal enum WorkshopPreviewImageFormat
{
    Unknown,
    Png,
    Jpeg,
    Gif,
    Webp,
    Bmp,
    Tga
}

internal sealed record WorkshopPreviewImageInfo(
    WorkshopPreviewImageFormat Format,
    string CanonicalExtension,
    int Width,
    int Height,
    long FileSizeBytes,
    int FrameCount,
    bool IsAnimated,
    bool IsSteamSupportedFormat,
    bool ExceedsSteamLimit,
    bool HasExtensionMismatch);

internal sealed record WorkshopPreviewImportResult(
    string SavedPath,
    WorkshopPreviewImageInfo Info,
    bool ConvertedFromUnsupportedFormat);

internal static class WorkshopPreviewImageProcessor
{
    public const int MaxWidth = 1920;
    public const int MaxHeight = 1080;
    public const long MaxUploadBytes = 1024 * 1024;
    private const long OptimizedTargetBytes = 1_000_000;
    public const string Extension = ".jpg";

    internal const long MaxSourceBytes = 32L * 1024L * 1024L;

    private const float InitialJpegQuality = 0.86f;
    private const float MinimumJpegQuality = 0.58f;
    private const float JpegQualityStep = 0.07f;
    private const double ResizeStep = 0.85d;

    private const byte FlattenBackgroundR = 0x14;
    private const byte FlattenBackgroundG = 0x18;
    private const byte FlattenBackgroundB = 0x1F;

    public static WorkshopPreviewImageFormat DetectFormat(ReadOnlySpan<byte> bytes)
    {
        if (GifImageDecoder.IsGif(bytes))
            return WorkshopPreviewImageFormat.Gif;

        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 &&
            bytes[1] == 0x50 &&
            bytes[2] == 0x4E &&
            bytes[3] == 0x47 &&
            bytes[4] == 0x0D &&
            bytes[5] == 0x0A &&
            bytes[6] == 0x1A &&
            bytes[7] == 0x0A)
            return WorkshopPreviewImageFormat.Png;

        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF &&
            bytes[1] == 0xD8 &&
            bytes[2] == 0xFF)
            return WorkshopPreviewImageFormat.Jpeg;

        if (bytes.Length >= 12 &&
            bytes[0] == (byte)'R' &&
            bytes[1] == (byte)'I' &&
            bytes[2] == (byte)'F' &&
            bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' &&
            bytes[9] == (byte)'E' &&
            bytes[10] == (byte)'B' &&
            bytes[11] == (byte)'P')
            return WorkshopPreviewImageFormat.Webp;

        if (bytes.Length >= 2 &&
            bytes[0] == (byte)'B' &&
            bytes[1] == (byte)'M')
            return WorkshopPreviewImageFormat.Bmp;

        return WorkshopPreviewImageFormat.Unknown;
    }

    public static string GetCanonicalExtension(WorkshopPreviewImageFormat format)
    {
        return format switch
        {
            WorkshopPreviewImageFormat.Png => ".png",
            WorkshopPreviewImageFormat.Jpeg => ".jpg",
            WorkshopPreviewImageFormat.Gif => ".gif",
            WorkshopPreviewImageFormat.Webp => ".webp",
            WorkshopPreviewImageFormat.Bmp => ".bmp",
            WorkshopPreviewImageFormat.Tga => ".tga",
            _ => string.Empty
        };
    }

    public static bool IsSteamSupported(WorkshopPreviewImageFormat format)
    {
        return format is WorkshopPreviewImageFormat.Png
            or WorkshopPreviewImageFormat.Jpeg
            or WorkshopPreviewImageFormat.Gif;
    }

    public static WorkshopPreviewImageInfo? InspectFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var fileInfo = new FileInfo(path);
            var fileSizeBytes = fileInfo.Length;
            var currentExtension = Path.GetExtension(path);

            if (fileSizeBytes == 0)
                return new WorkshopPreviewImageInfo(
                    WorkshopPreviewImageFormat.Unknown,
                    string.Empty,
                    0,
                    0,
                    0,
                    0,
                    false,
                    false,
                    false,
                    false);

            if (fileSizeBytes > MaxSourceBytes)
                return InspectLargeFileHeader(path, fileSizeBytes, currentExtension);

            var bytes = File.ReadAllBytes(path);
            return InspectBytes(bytes, fileSizeBytes, currentExtension);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.Logger.Warn($"Failed to inspect preview image '{path}': {ex.Message}");
            return null;
        }
    }

    public static WorkshopPreviewImportResult ImportFilePreservingOriginal(
        string sourcePath,
        Func<string, string> resolveTargetPathForExtension)
    {
        ArgumentNullException.ThrowIfNull(resolveTargetPathForExtension);

        var fileInfo = new FileInfo(sourcePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException($"Preview source image not found: {sourcePath}", sourcePath);
        if (fileInfo.Length > MaxSourceBytes)
            throw new InvalidOperationException(
                $"Preview source image is too large ({fileInfo.Length} bytes). Maximum source size is {MaxSourceBytes} bytes.");

        var bytes = File.ReadAllBytes(sourcePath);
        return SaveBytesPreservingSupportedFormat(bytes, Path.GetExtension(sourcePath), resolveTargetPathForExtension);
    }

    public static async Task<WorkshopPreviewImportResult> SaveRemoteContentPreservingFormatAsync(
        HttpContent content,
        Func<string, string> resolveTargetPathForExtension)
    {
        ArgumentNullException.ThrowIfNull(resolveTargetPathForExtension);

        var bytes = await ReadLimitedBytesAsync(content);
        return SaveBytesPreservingSupportedFormat(bytes, null, resolveTargetPathForExtension);
    }

    public static WorkshopPreviewImageInfo OptimizeFileToJpg(string sourcePath, string targetJpgPath)
    {
        var fileInfo = new FileInfo(sourcePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException($"Preview source image not found: {sourcePath}", sourcePath);
        if (fileInfo.Length > MaxSourceBytes)
            throw new InvalidOperationException(
                $"Preview source image is too large ({fileInfo.Length} bytes). Maximum source size is {MaxSourceBytes} bytes.");

        var bytes = File.ReadAllBytes(sourcePath);
        var format = DetectFormatWithExtensionHint(bytes, Path.GetExtension(sourcePath));

        using var image = LoadImageForJpgOptimization(bytes, format, sourcePath);
        SaveOptimizedImageAtomically(image, targetJpgPath);

        return InspectFile(targetJpgPath) ??
               throw new InvalidOperationException($"Failed to inspect optimized preview image '{targetJpgPath}'.");
    }

    public static void SaveOptimizedFile(string source, string target)
    {
        OptimizeFileToJpg(source, target);
    }

    public static async Task SaveOptimizedContentAsync(HttpContent content, string target)
    {
        var bytes = await ReadLimitedBytesAsync(content);
        var format = DetectFormat(bytes);

        using var image = LoadImageForJpgOptimization(bytes, format, "remote preview image");
        SaveOptimizedImageAtomically(image, target);
    }

    public static void EnsureUploadable(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var info = new FileInfo(path);
        if (info.Length > MaxUploadBytes)
            throw new InvalidOperationException(
                $"Preview image '{path}' is too large for Steam Workshop ({info.Length} bytes). Steam Workshop's maximum preview size is {MaxUploadBytes} bytes (1 MB).");

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Preview image '{path}' uses unsupported extension '{extension}'. Use JPG, PNG, or GIF.");

        Span<byte> header = stackalloc byte[16];
        int bytesRead;
        using (var stream = File.OpenRead(path))
            bytesRead = ReadHeaderBytes(stream, header);

        var detectedFormat = DetectFormat(header[..bytesRead]);
        if (!IsSteamSupported(detectedFormat))
            throw new InvalidOperationException(
                $"Preview image '{path}' does not contain a valid JPG, PNG, or GIF header (detected: {detectedFormat}).");
    }

    internal static bool TryLoadStaticImageFromBuffer(
        byte[] bytes,
        WorkshopPreviewImageFormat detectedFormat,
        out Image? image,
        out WorkshopPreviewImageFormat resolvedFormat)
    {
        image = null;
        resolvedFormat = WorkshopPreviewImageFormat.Unknown;

        if (bytes.Length == 0 || detectedFormat == WorkshopPreviewImageFormat.Gif)
            return false;

        if (detectedFormat != WorkshopPreviewImageFormat.Unknown)
        {
            if (TryLoadWithSpecificFormat(bytes, detectedFormat, out image))
            {
                resolvedFormat = detectedFormat;
                return true;
            }

            return false;
        }

        ReadOnlySpan<WorkshopPreviewImageFormat> fallbackOrder =
        [
            WorkshopPreviewImageFormat.Png,
            WorkshopPreviewImageFormat.Jpeg,
            WorkshopPreviewImageFormat.Webp,
            WorkshopPreviewImageFormat.Bmp,
            WorkshopPreviewImageFormat.Tga
        ];

        foreach (var candidateFormat in fallbackOrder)
        {
            if (!TryLoadWithSpecificFormat(bytes, candidateFormat, out image))
                continue;

            resolvedFormat = candidateFormat;
            return true;
        }

        return false;
    }

    private static WorkshopPreviewImportResult SaveBytesPreservingSupportedFormat(
        byte[] bytes,
        string? sourceExtension,
        Func<string, string> resolveTargetPathForExtension)
    {
        var format = DetectFormatWithExtensionHint(bytes, sourceExtension);
        if (IsSteamSupported(format))
        {
            var extension = GetCanonicalExtension(format);
            var target = resolveTargetPathForExtension(extension);
            WriteBytesAtomically(target, bytes);

            var info = InspectFile(target) ??
                       throw new InvalidOperationException($"Failed to inspect saved preview image '{target}'.");
            return new WorkshopPreviewImportResult(target, info, false);
        }

        if (!TryLoadStaticImageFromBuffer(bytes, format, out var image, out _) || image == null)
            throw new InvalidOperationException("Unsupported or unreadable preview image format.");

        using (image)
        {
            if (image.GetWidth() <= MaxWidth && image.GetHeight() <= MaxHeight)
            {
                var pngBytes = image.SavePngToBuffer();
                if (pngBytes.Length > 0 && pngBytes.Length <= OptimizedTargetBytes)
                {
                    var pngTarget = resolveTargetPathForExtension(".png");
                    WriteBytesAtomically(pngTarget, pngBytes);

                    var pngInfo = InspectFile(pngTarget) ??
                                  throw new InvalidOperationException(
                                      $"Failed to inspect saved preview image '{pngTarget}'.");
                    return new WorkshopPreviewImportResult(pngTarget, pngInfo, true);
                }
            }

            var jpgTarget = resolveTargetPathForExtension(".jpg");
            SaveOptimizedImageAtomically(image, jpgTarget);

            var jpgInfo = InspectFile(jpgTarget) ??
                          throw new InvalidOperationException($"Failed to inspect saved preview image '{jpgTarget}'.");
            return new WorkshopPreviewImportResult(jpgTarget, jpgInfo, true);
        }
    }

    private static WorkshopPreviewImageInfo InspectBytes(byte[] bytes, long fileSizeBytes, string? currentExtension)
    {
        var format = DetectFormatWithExtensionHint(bytes, currentExtension);
        var width = 0;
        var height = 0;
        var frameCount = 0;
        var isAnimated = false;

        if (format == WorkshopPreviewImageFormat.Gif)
        {
            if (GifImageDecoder.TryInspect(bytes, out var gif))
            {
                width = gif.Width;
                height = gif.Height;
                frameCount = Math.Max(1, gif.FrameCount);
                isAnimated = gif.IsAnimated;
            }
        }
        else if (TryLoadStaticImageFromBuffer(bytes, format, out var image, out var resolvedFormat) && image != null)
        {
            using (image)
            {
                width = image.GetWidth();
                height = image.GetHeight();
            }

            if (format == WorkshopPreviewImageFormat.Unknown)
                format = resolvedFormat;

            frameCount = 1;
            isAnimated = false;
        }

        var canonicalExtension = GetCanonicalExtension(format);
        return new WorkshopPreviewImageInfo(
            format,
            canonicalExtension,
            width,
            height,
            fileSizeBytes,
            frameCount,
            isAnimated,
            IsSteamSupported(format),
            fileSizeBytes > MaxUploadBytes,
            ComputeExtensionMismatch(format, canonicalExtension, currentExtension));
    }

    private static WorkshopPreviewImageInfo InspectLargeFileHeader(
        string path,
        long fileSizeBytes,
        string? currentExtension)
    {
        Span<byte> header = stackalloc byte[32];
        int bytesRead;
        using (var stream = File.OpenRead(path))
            bytesRead = ReadHeaderBytes(stream, header);

        var slice = header[..bytesRead];
        var format = DetectFormatWithExtensionHint(slice, currentExtension);
        var width = 0;
        var height = 0;

        switch (format)
        {
            case WorkshopPreviewImageFormat.Gif when slice.Length >= 10:
                width = BinaryPrimitives.ReadUInt16LittleEndian(slice.Slice(6, 2));
                height = BinaryPrimitives.ReadUInt16LittleEndian(slice.Slice(8, 2));
                break;

            case WorkshopPreviewImageFormat.Png when slice.Length >= 24 &&
                                                     slice[12] == (byte)'I' &&
                                                     slice[13] == (byte)'H' &&
                                                     slice[14] == (byte)'D' &&
                                                     slice[15] == (byte)'R':
            {
                var rawWidth = BinaryPrimitives.ReadUInt32BigEndian(slice.Slice(16, 4));
                var rawHeight = BinaryPrimitives.ReadUInt32BigEndian(slice.Slice(20, 4));
                if (rawWidth <= int.MaxValue && rawHeight <= int.MaxValue)
                {
                    width = (int)rawWidth;
                    height = (int)rawHeight;
                }

                break;
            }

            case WorkshopPreviewImageFormat.Bmp when slice.Length >= 26:
            {
                var rawWidth = BinaryPrimitives.ReadInt32LittleEndian(slice.Slice(18, 4));
                var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(slice.Slice(22, 4));
                if (rawWidth > 0 && rawHeight != int.MinValue)
                {
                    width = rawWidth;
                    height = Math.Abs(rawHeight);
                }

                break;
            }
        }

        var frameCount = format == WorkshopPreviewImageFormat.Unknown ? 0 : 1;
        var canonicalExtension = GetCanonicalExtension(format);
        return new WorkshopPreviewImageInfo(
            format,
            canonicalExtension,
            width,
            height,
            fileSizeBytes,
            frameCount,
            false,
            IsSteamSupported(format),
            fileSizeBytes > MaxUploadBytes,
            ComputeExtensionMismatch(format, canonicalExtension, currentExtension));
    }

    private static WorkshopPreviewImageFormat DetectFormatWithExtensionHint(ReadOnlySpan<byte> bytes, string? extension)
    {
        var format = DetectFormat(bytes);
        if (format == WorkshopPreviewImageFormat.Unknown &&
            string.Equals(extension, ".tga", StringComparison.OrdinalIgnoreCase))
            return WorkshopPreviewImageFormat.Tga;

        return format;
    }

    private static bool ComputeExtensionMismatch(
        WorkshopPreviewImageFormat format,
        string canonicalExtension,
        string? currentExtension)
    {
        if (string.IsNullOrEmpty(canonicalExtension))
            return false;

        if (string.IsNullOrWhiteSpace(currentExtension))
            return true;

        if (string.Equals(currentExtension, canonicalExtension, StringComparison.OrdinalIgnoreCase))
            return false;

        if (format == WorkshopPreviewImageFormat.Jpeg &&
            string.Equals(currentExtension, ".jpeg", StringComparison.OrdinalIgnoreCase))
            return false;

        return true;
    }

    private static bool TryLoadWithSpecificFormat(
        byte[] bytes,
        WorkshopPreviewImageFormat format,
        out Image? image)
    {
        image = null;
        var candidate = new Image();
        var error = format switch
        {
            WorkshopPreviewImageFormat.Png => candidate.LoadPngFromBuffer(bytes),
            WorkshopPreviewImageFormat.Jpeg => candidate.LoadJpgFromBuffer(bytes),
            WorkshopPreviewImageFormat.Webp => candidate.LoadWebpFromBuffer(bytes),
            WorkshopPreviewImageFormat.Bmp => candidate.LoadBmpFromBuffer(bytes),
            WorkshopPreviewImageFormat.Tga => candidate.LoadTgaFromBuffer(bytes),
            _ => Error.FileUnrecognized
        };

        if (error == Error.Ok && !candidate.IsEmpty() && candidate.GetWidth() > 0 && candidate.GetHeight() > 0)
        {
            image = candidate;
            return true;
        }

        candidate.Dispose();
        return false;
    }

    private static Image LoadImageForJpgOptimization(
        byte[] bytes,
        WorkshopPreviewImageFormat format,
        string sourceDescription)
    {
        if (format == WorkshopPreviewImageFormat.Gif)
        {
            if (!GifImageDecoder.TryDecode(bytes, out var gif, 1) || gif == null || gif.Frames.Count == 0)
                throw new InvalidOperationException($"Failed to decode GIF preview image: {sourceDescription}");

            var flattened = FlattenRgbaPixels(
                gif.Frames[0].RgbaPixels,
                FlattenBackgroundR,
                FlattenBackgroundG,
                FlattenBackgroundB);
            var gifImage = Image.CreateFromData(gif.Width, gif.Height, false, Image.Format.Rgba8, flattened);
            gifImage.Convert(Image.Format.Rgb8);
            return gifImage;
        }

        if (!TryLoadStaticImageFromBuffer(bytes, format, out var image, out _) || image == null)
            throw new InvalidOperationException($"Failed to load preview image: {sourceDescription}");

        return image;
    }

    private static async Task<byte[]> ReadLimitedBytesAsync(HttpContent content)
    {
        var length = content.Headers.ContentLength;
        if (length > MaxSourceBytes)
            throw new InvalidOperationException(
                $"Remote preview image is too large ({length} bytes). Maximum source size is {MaxSourceBytes} bytes.");

        await using var source = await content.ReadAsStreamAsync();
        using var destination = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(buffer);
            if (read == 0)
                return destination.ToArray();

            if (destination.Length + read > MaxSourceBytes)
                throw new InvalidOperationException(
                    $"Remote preview image is too large. Maximum source size is {MaxSourceBytes} bytes.");

            destination.Write(buffer, 0, read);
        }
    }

    private static int ReadHeaderBytes(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
                break;
            total += read;
        }

        return total;
    }

    private static void WriteBytesAtomically(string targetPath, byte[] bytes)
    {
        var fullTargetPath = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(fullTargetPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(
            string.IsNullOrWhiteSpace(directory) ? "." : directory,
            $".{Path.GetFileName(fullTargetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, fullTargetPath, true);
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static void SaveOptimizedImageAtomically(Image image, string targetJpgPath)
    {
        var fullTargetPath = Path.GetFullPath(targetJpgPath);
        var directory = Path.GetDirectoryName(fullTargetPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        FlattenImageAlphaIfNeeded(image);
        ResizeToBounds(image);

        var tempPath = Path.Combine(
            string.IsNullOrWhiteSpace(directory) ? "." : directory,
            $".{Path.GetFileNameWithoutExtension(fullTargetPath)}.{Guid.NewGuid():N}.tmp.jpg");

        try
        {
            var quality = InitialJpegQuality;
            while (true)
            {
                var error = image.SaveJpg(tempPath, quality);
                if (error != Error.Ok)
                    throw new InvalidOperationException($"Failed to save preview image '{targetJpgPath}': {error}");

                var length = new FileInfo(tempPath).Length;
                if (length <= OptimizedTargetBytes)
                {
                    File.Move(tempPath, fullTargetPath, true);
                    return;
                }

                if (quality > MinimumJpegQuality)
                {
                    quality = Math.Max(MinimumJpegQuality, quality - JpegQualityStep);
                    continue;
                }

                var width = image.GetWidth();
                var height = image.GetHeight();
                if (width <= 640 && height <= 360)
                    throw new InvalidOperationException(
                        $"Preview image could not be compressed under {OptimizedTargetBytes} bytes.");

                image.Resize(
                    Math.Max(1, (int)Math.Round(width * ResizeStep)),
                    Math.Max(1, (int)Math.Round(height * ResizeStep)),
                    Image.Interpolation.Lanczos);
                quality = InitialJpegQuality;
            }
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static void FlattenImageAlphaIfNeeded(Image image)
    {
        if (image.IsEmpty() || image.DetectAlpha() == Image.AlphaMode.None)
            return;

        if (image.GetFormat() != Image.Format.Rgba8)
            image.Convert(Image.Format.Rgba8);

        var width = image.GetWidth();
        var height = image.GetHeight();
        var level0Bytes = (long)width * height * 4L;
        if (level0Bytes <= 0 || level0Bytes > int.MaxValue)
            return;

        var rawPixels = image.GetData();
        if (rawPixels.Length < level0Bytes)
            return;

        var flattened = FlattenRgbaPixels(
            rawPixels.AsSpan(0, (int)level0Bytes),
            FlattenBackgroundR,
            FlattenBackgroundG,
            FlattenBackgroundB);
        image.SetData(width, height, false, Image.Format.Rgba8, flattened);
        image.Convert(Image.Format.Rgb8);
    }

    private static byte[] FlattenRgbaPixels(ReadOnlySpan<byte> rgbaPixels, byte bgR, byte bgG, byte bgB)
    {
        var result = new byte[rgbaPixels.Length];
        for (var i = 0; i + 3 < rgbaPixels.Length; i += 4)
        {
            var alpha = rgbaPixels[i + 3];
            if (alpha == 255)
            {
                result[i] = rgbaPixels[i];
                result[i + 1] = rgbaPixels[i + 1];
                result[i + 2] = rgbaPixels[i + 2];
                result[i + 3] = 255;
            }
            else if (alpha == 0)
            {
                result[i] = bgR;
                result[i + 1] = bgG;
                result[i + 2] = bgB;
                result[i + 3] = 255;
            }
            else
            {
                var invAlpha = 255 - alpha;
                result[i] = (byte)((rgbaPixels[i] * alpha + bgR * invAlpha + 127) / 255);
                result[i + 1] = (byte)((rgbaPixels[i + 1] * alpha + bgG * invAlpha + 127) / 255);
                result[i + 2] = (byte)((rgbaPixels[i + 2] * alpha + bgB * invAlpha + 127) / 255);
                result[i + 3] = 255;
            }
        }

        return result;
    }

    private static void ResizeToBounds(Image image)
    {
        var width = image.GetWidth();
        var height = image.GetHeight();
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Preview image has invalid dimensions.");

        var scale = Math.Min(MaxWidth / (double)width, MaxHeight / (double)height);
        if (scale >= 1d)
            return;

        image.Resize(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)),
            Image.Interpolation.Lanczos);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
