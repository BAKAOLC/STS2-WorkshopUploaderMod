using Godot;

namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopPreviewImageProcessor
{
    public const int MaxWidth = 1920;
    public const int MaxHeight = 1080;
    public const long MaxUploadBytes = 1_000_000;
    public const string Extension = ".jpg";

    private const long MaxSourceBytes = 32L * 1024L * 1024L;
    private const float InitialJpegQuality = 0.86f;
    private const float MinimumJpegQuality = 0.58f;
    private const float JpegQualityStep = 0.07f;
    private const double ResizeStep = 0.85d;

    public static void SaveOptimizedFile(string source, string target)
    {
        var info = new FileInfo(source);
        if (info.Exists && info.Length > MaxSourceBytes)
            throw new InvalidOperationException(
                $"Preview source image is too large ({info.Length} bytes). Maximum source size is {MaxSourceBytes} bytes.");

        var image = Image.LoadFromFile(source);
        if (image == null || image.IsEmpty())
            throw new InvalidOperationException($"Failed to load preview image: {source}");

        SaveOptimizedImage(image, target);
    }

    public static async Task SaveOptimizedContentAsync(HttpContent content, string target)
    {
        var bytes = await ReadLimitedBytesAsync(content);
        var image = LoadImageFromBuffer(bytes);
        SaveOptimizedImage(image, target);
    }

    public static void EnsureUploadable(string path)
    {
        if (!File.Exists(path))
            return;

        var info = new FileInfo(path);
        if (info.Length > MaxUploadBytes)
            throw new InvalidOperationException(
                $"Preview image '{path}' is too large for Steam Workshop ({info.Length} bytes). Maximum is {MaxUploadBytes} bytes.");

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gif", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Preview image '{path}' uses unsupported extension '{extension}'. Use JPG, PNG, or GIF.");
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

    private static Image LoadImageFromBuffer(byte[] bytes)
    {
        foreach (var loader in Loaders())
        {
            var image = new Image();
            if (loader(image, bytes) == Error.Ok && !image.IsEmpty())
                return image;
        }

        throw new InvalidOperationException("Failed to load remote preview image.");
    }

    private static IEnumerable<Func<Image, byte[], Error>> Loaders()
    {
        yield return static (image, bytes) => image.LoadJpgFromBuffer(bytes);
        yield return static (image, bytes) => image.LoadPngFromBuffer(bytes);
        yield return static (image, bytes) => image.LoadWebpFromBuffer(bytes);
        yield return static (image, bytes) => image.LoadBmpFromBuffer(bytes);
        yield return static (image, bytes) => image.LoadTgaFromBuffer(bytes);
    }

    private static void SaveOptimizedImage(Image image, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        ResizeToBounds(image);

        var quality = InitialJpegQuality;
        while (true)
        {
            var error = image.SaveJpg(target, quality);
            if (error != Error.Ok)
                throw new InvalidOperationException($"Failed to save preview image '{target}': {error}");

            var length = new FileInfo(target).Length;
            if (length <= MaxUploadBytes)
                return;

            if (quality > MinimumJpegQuality)
            {
                quality = Math.Max(MinimumJpegQuality, quality - JpegQualityStep);
                continue;
            }

            var width = image.GetWidth();
            var height = image.GetHeight();
            if (width <= 640 && height <= 360)
            {
                File.Delete(target);
                throw new InvalidOperationException(
                    $"Preview image could not be compressed under {MaxUploadBytes} bytes.");
            }

            image.Resize(
                Math.Max(1, (int)Math.Round(width * ResizeStep)),
                Math.Max(1, (int)Math.Round(height * ResizeStep)),
                Image.Interpolation.Lanczos);
            quality = InitialJpegQuality;
        }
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
}
