using Godot;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopPreviewTextureRect : TextureRect
{
    private const double MaxDeltaClampSeconds = 0.25d;
    private const double MinimumFrameDelaySeconds = 0.02d;

    private double[] _frameDelays = [];
    private double _frameElapsed;
    private int _frameIndex;
    private ImageTexture[] _frames = [];

    public WorkshopPreviewTextureRect()
    {
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.KeepAspectCentered;
        MouseFilter = MouseFilterEnum.Ignore;
        SetProcess(false);
    }

    public WorkshopPreviewImageInfo? CurrentImageInfo { get; private set; }

    public override void _Ready()
    {
        base._Ready();
        SetProcess(_frames.Length > 1);
    }

    public bool LoadFromFile(string path)
    {
        ClearPreview();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        byte[] bytes;
        try
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length == 0)
            {
                CurrentImageInfo = WorkshopPreviewImageProcessor.InspectFile(path);
                return false;
            }

            if (fileInfo.Length > WorkshopPreviewImageProcessor.MaxSourceBytes)
            {
                CurrentImageInfo = WorkshopPreviewImageProcessor.InspectFile(path);
                Main.Logger.Warn(
                    $"Preview image '{path}' exceeds maximum readable size ({fileInfo.Length} bytes).");
                return false;
            }

            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.Logger.Warn($"Failed to read preview image '{path}': {ex.Message}");
            return false;
        }

        CurrentImageInfo = WorkshopPreviewImageProcessor.InspectFile(path);

        var detectedFormat = WorkshopPreviewImageProcessor.DetectFormat(bytes);
        if (detectedFormat == WorkshopPreviewImageFormat.Gif)
        {
            if (!GifImageDecoder.TryDecode(bytes, out var decoded) || decoded == null || decoded.Frames.Count == 0)
            {
                Main.Logger.Warn($"Failed to decode GIF preview image '{path}'.");
                return false;
            }

            var frameCount = decoded.Frames.Count;
            var textures = new ImageTexture[frameCount];
            var delays = new double[frameCount];

            for (var i = 0; i < frameCount; i++)
            {
                var frame = decoded.Frames[i];
                using var frameImage = Image.CreateFromData(
                    decoded.Width,
                    decoded.Height,
                    false,
                    Image.Format.Rgba8,
                    frame.RgbaPixels);
                textures[i] = ImageTexture.CreateFromImage(frameImage);
                delays[i] = Math.Max(frame.DelaySeconds, MinimumFrameDelaySeconds);
            }

            _frames = textures;
            _frameDelays = delays;
            _frameIndex = 0;
            _frameElapsed = 0d;
            Texture = _frames[0];
            if (_frames.Length > 1)
                SetProcess(true);

            QueueRedraw();
            return true;
        }

        var formatHint = detectedFormat == WorkshopPreviewImageFormat.Unknown &&
                         string.Equals(Path.GetExtension(path), ".tga", StringComparison.OrdinalIgnoreCase)
            ? WorkshopPreviewImageFormat.Tga
            : detectedFormat;

        if (!WorkshopPreviewImageProcessor.TryLoadStaticImageFromBuffer(bytes, formatHint, out var image, out _) ||
            image == null)
        {
            Main.Logger.Warn($"Failed to decode preview image '{path}'.");
            return false;
        }

        using (image)
        {
            Texture = ImageTexture.CreateFromImage(image);
        }

        QueueRedraw();
        return true;
    }

    public void ClearPreview()
    {
        SetProcess(false);
        _frames = [];
        _frameDelays = [];
        _frameIndex = 0;
        _frameElapsed = 0d;
        Texture = null;
        CurrentImageInfo = null;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_frames.Length <= 1 || !IsVisibleInTree())
            return;

        _frameElapsed += Math.Min(Math.Max(delta, 0d), MaxDeltaClampSeconds);

        var advanced = false;
        var steps = 0;
        while (_frameElapsed >= _frameDelays[_frameIndex] && steps < _frames.Length)
        {
            _frameElapsed -= _frameDelays[_frameIndex];
            _frameIndex = (_frameIndex + 1) % _frames.Length;
            advanced = true;
            steps++;
        }

        if (advanced)
            Texture = _frames[_frameIndex];
    }

    public override void _ExitTree()
    {
        ClearPreview();
        base._ExitTree();
    }
}
