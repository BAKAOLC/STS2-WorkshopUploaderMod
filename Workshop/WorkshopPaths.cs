using Godot;

namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopPaths
{
    public const string RecordDirectoryName = ".sts2-workshop-uploader";
    private const string MetadataFileName = "workshop.workshop";
    private const string StateFileName = "state.workshop";
    private const string LegacyMetadataFileName = "workshop.json";
    private const string LegacyStateFileName = "state.json";
    private static readonly string[] PreviewExtensions = [".gif", ".png", ".jpg", ".jpeg"];
    private const string AdditionalPreviewsDirectoryName = "additional_previews";
    public const string PlaceholderPreviewResourceName = "STS2WorkshopUploader.Data.workshop_placeholder.png";
    public const string TitleFileName = "title.txt";
    public const string DescriptionMarkdownFileName = "description.md";
    private const string ChangeNoteMarkdownFileName = "change_note.md";
    private const string LocalizedDirectoryName = "localized";

    public static string ResolveDefaultModsRoot()
    {
        var executable = OS.GetExecutablePath();
        var gameRoot = Path.GetDirectoryName(executable);
        return string.IsNullOrWhiteSpace(gameRoot) ? string.Empty : Path.Combine(gameRoot, "mods");
    }

    public static string RecordDirectory(string modPath)
    {
        return Path.Combine(modPath, RecordDirectoryName);
    }

    public static string MetadataFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), MetadataFileName);
    }

    private static string LegacyMetadataFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), LegacyMetadataFileName);
    }

    public static string StateFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), StateFileName);
    }

    private static string LegacyStateFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), LegacyStateFileName);
    }

    public static void MigrateLegacyRecordFiles(string modPath)
    {
        MoveLegacyFile(LegacyMetadataFile(modPath), MetadataFile(modPath));
        MoveLegacyFile(LegacyStateFile(modPath), StateFile(modPath));
    }

    private static void MoveLegacyFile(string oldPath, string newPath)
    {
        if (!File.Exists(oldPath) || File.Exists(newPath))
            return;

        var dir = Path.GetDirectoryName(newPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
        File.Move(oldPath, newPath);
    }

    public static string PreviewFileForExtension(string modPath, string extension)
    {
        return Path.Combine(RecordDirectory(modPath), $"preview{NormalizePreviewExtension(extension)}");
    }

    public static string DefaultPlaceholderPreviewFile(string modPath)
    {
        return PreviewFileForExtension(modPath, ".png");
    }

    public static string PreviewFile(string modPath)
    {
        var recordDir = RecordDirectory(modPath);
        string? bestPath = null;
        var bestTimestamp = DateTime.MinValue;
        var hasTimestamp = false;

        foreach (var extension in PreviewExtensions)
        {
            var candidate = Path.Combine(recordDir, $"preview{extension}");
            if (!File.Exists(candidate))
                continue;

            if (bestPath == null)
            {
                bestPath = candidate;
                continue;
            }

            if (!hasTimestamp)
            {
                bestTimestamp = File.GetLastWriteTimeUtc(bestPath);
                hasTimestamp = true;
            }

            var timestamp = File.GetLastWriteTimeUtc(candidate);
            if (timestamp > bestTimestamp)
            {
                bestPath = candidate;
                bestTimestamp = timestamp;
            }
        }

        return bestPath ?? DefaultPlaceholderPreviewFile(modPath);
    }

    public static string PreviewWriteFile(string modPath)
    {
        return PreviewFileForExtension(modPath, ".jpg");
    }

    public static void DeleteOtherPreviewFiles(string modPath, string keepPath)
    {
        var recordDir = RecordDirectory(modPath);
        var fullKeepPath = string.IsNullOrWhiteSpace(keepPath) ? string.Empty : Path.GetFullPath(keepPath);

        foreach (var extension in PreviewExtensions)
        {
            var candidate = Path.Combine(recordDir, $"preview{extension}");
            if (!File.Exists(candidate))
                continue;

            var fullCandidate = Path.GetFullPath(candidate);
            if (!string.Equals(fullCandidate, fullKeepPath, StringComparison.OrdinalIgnoreCase))
                File.Delete(candidate);
        }
    }

    public static void DeleteLegacyPreviewFiles(string modPath)
    {
        DeleteOtherPreviewFiles(modPath, PreviewWriteFile(modPath));
    }

    private static string NormalizePreviewExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return ".png";

        var normalized = extension.Trim().ToLowerInvariant();
        if (!normalized.StartsWith('.'))
            normalized = $".{normalized}";

        if (normalized == ".")
            return ".png";

        return normalized == ".jpeg" ? ".jpg" : normalized;
    }

    public static string AdditionalPreviewsDirectory(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), AdditionalPreviewsDirectoryName);
    }

    public static string AdditionalPreviewFile(string modPath, string fileName)
    {
        return Path.Combine(AdditionalPreviewsDirectory(modPath), NormalizeAdditionalPreviewFileName(fileName));
    }

    public static string NormalizeAdditionalPreviewFileName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(name) ? "preview.jpg" : name;
    }

    public static string TitleFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), TitleFileName);
    }

    public static string DescriptionMarkdownFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), DescriptionMarkdownFileName);
    }

    public static string ChangeNoteMarkdownFile(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), ChangeNoteMarkdownFileName);
    }

    public static string LocalizedDirectory(string modPath)
    {
        return Path.Combine(RecordDirectory(modPath), LocalizedDirectoryName);
    }

    private static string StagingRoot()
    {
        return ProjectSettings.GlobalizePath($"user://mod_data/{Const.ModId}/staging");
    }

    public static string StagingDirectory(string modId)
    {
        var safeId = string.Join("_", modId.Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(StagingRoot(), safeId);
    }

    public static string DisplayPath(string path)
    {
        return string.IsNullOrWhiteSpace(path) ? "(not set)" : path;
    }
}
