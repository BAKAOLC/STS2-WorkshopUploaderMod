using System.Globalization;
using System.Text;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Cli;

internal sealed class StatusCommandOptions
{
    public string? WorkspaceDirectory { get; set; }
    public string? ModDirectory { get; set; }
    public string? ContentDirectory { get; set; }
    public ulong? ItemId { get; set; }
}

/// <summary>
/// Standalone review status runner for the CLI. Intentionally references no Steamworks or Godot types so
/// <c>status</c> can run without Steam running or installed.
/// </summary>
internal static class CliStatusRunner
{
    private const string RecordDirectoryName = ".sts2-workshop-uploader";

    public static async Task<int> RunStatusAsync(StatusCommandOptions options)
    {
        var sourceCount =
            (string.IsNullOrWhiteSpace(options.WorkspaceDirectory) ? 0 : 1) +
            (string.IsNullOrWhiteSpace(options.ModDirectory) ? 0 : 1) +
            (string.IsNullOrWhiteSpace(options.ContentDirectory) ? 0 : 1);

        if (sourceCount == 0)
        {
            Console.Error.WriteLine(
                "The workspace must be specified (-w/--workspace, --mod-dir, or --content): the status is looked up by the files that were uploaded from it.");
            return 1;
        }

        if (sourceCount > 1)
        {
            Console.Error.WriteLine("Specify only one status source: -w/--workspace, --mod-dir, or --content.");
            return 1;
        }

        ulong itemId;
        string contentKey;
        bool fromFolder;
        string sourceLabel;
        string folderHintNoun;

        if (!string.IsNullOrWhiteSpace(options.WorkspaceDirectory))
        {
            if (!TryResolveWorkspace(
                    Path.GetFullPath(options.WorkspaceDirectory),
                    options.ItemId,
                    out itemId,
                    out contentKey,
                    out fromFolder))
                return 1;

            sourceLabel = fromFolder ? "the files in the content folder" : "your last upload from this workspace";
            folderHintNoun = "content folder";
        }
        else if (!string.IsNullOrWhiteSpace(options.ModDirectory))
        {
            if (!TryResolveModDirectory(
                    Path.GetFullPath(options.ModDirectory),
                    options.ItemId,
                    out itemId,
                    out contentKey,
                    out fromFolder))
                return 1;

            sourceLabel = fromFolder ? "the files in the mod directory" : "your last upload from this mod directory";
            folderHintNoun = "mod directory";
        }
        else
        {
            if (!TryResolveDirectContent(
                    Path.GetFullPath(options.ContentDirectory!),
                    options.ItemId,
                    out itemId,
                    out contentKey))
                return 1;

            fromFolder = true;
            sourceLabel = "the files in the content folder";
            folderHintNoun = "content folder";
        }

        var service = WorkshopReviewClient.ResolveServiceUri();
        if (service == null)
        {
            Console.Error.WriteLine(
                $"This build doesn't know where the review service is. Set {WorkshopReviewClient.ServiceAddressVariable} to its https address.");
            return 1;
        }

        var answer = await WorkshopReviewClient.QueryAsync(
            service,
            itemId,
            contentKey,
            CancellationToken.None);

        if (answer == null)
        {
            Console.Error.WriteLine("Could not reach the review service. Your upload isn't affected; try again later.");
            return WorkshopReviewStatusParser.GetExitCode(WorkshopReviewState.Unreadable);
        }

        Console.WriteLine($"Workshop item {itemId}, {sourceLabel}:");
        foreach (var line in WorkshopReviewStatusParser.Describe(answer.Value))
            Console.WriteLine(line);

        if (answer.Value.State == WorkshopReviewState.NotSeen && fromFolder)
            Console.WriteLine(
                $"The status was looked up by the files in your {folderHintNoun}. That only finds your upload if they haven't changed since.");

        return WorkshopReviewStatusParser.GetExitCode(answer.Value.State);
    }

    private static bool TryResolveWorkspace(
        string workspaceDir,
        ulong? itemIdArg,
        out ulong itemId,
        out string contentKey,
        out bool fromFolder)
    {
        itemId = 0;
        contentKey = string.Empty;
        fromFolder = false;

        if (!Directory.Exists(workspaceDir))
        {
            Console.Error.WriteLine($"Workshop workspace directory does not exist: {workspaceDir}");
            return false;
        }

        var resolvedId = itemIdArg ?? ReadWorkspaceModId(workspaceDir);
        if (resolvedId == null)
            return false;

        itemId = resolvedId.Value;

        var uploadedContentPath = Path.Combine(workspaceDir, WorkshopReviewClient.OfficialUploadedContentFileName);
        var recordedKey = WorkshopReviewClient.ReadUploadedContentKeyFile(
            uploadedContentPath,
            msg => Console.Error.WriteLine($"[status] warn: {msg}"));
        if (recordedKey != null)
        {
            contentKey = recordedKey;
            fromFolder = false;
            return true;
        }

        var contentDir = Path.Combine(workspaceDir, "content");
        if (!Directory.Exists(contentDir))
        {
            Console.Error.WriteLine("There is no content directory in the workspace!");
            return false;
        }

        var computed = WorkshopReviewContentKey.FromDirectory(contentDir);
        if (!ValidateComputedContentKey(computed, "content directory"))
            return false;

        contentKey = computed.Key!;
        fromFolder = true;
        return true;
    }

    private static bool TryResolveModDirectory(
        string modDir,
        ulong? itemIdArg,
        out ulong itemId,
        out string contentKey,
        out bool fromFolder)
    {
        itemId = 0;
        contentKey = string.Empty;
        fromFolder = false;

        if (!Directory.Exists(modDir))
        {
            Console.Error.WriteLine($"Mod directory does not exist: {modDir}");
            return false;
        }

        var recordDir = Path.Combine(modDir, RecordDirectoryName);
        var metadataPath = Path.Combine(recordDir, "workshop.workshop");
        if (!File.Exists(metadataPath))
            metadataPath = Path.Combine(recordDir, "workshop.json");

        var statePath = Path.Combine(recordDir, "state.workshop");
        if (!File.Exists(statePath))
            statePath = Path.Combine(recordDir, "state.json");

        var metadata = File.Exists(metadataPath) ? WorkshopJson.Read<WorkshopMetadata>(metadataPath) : null;
        var state = File.Exists(statePath) ? WorkshopJson.Read<WorkshopUploadState>(statePath) : null;

        var resolvedId = itemIdArg ?? metadata?.WorkshopItemId ?? state?.WorkshopItemId;
        if (resolvedId is null or 0)
        {
            Console.Error.WriteLine(
                "No Workshop item ID found in .sts2-workshop-uploader/ metadata or state. Specify the ID using -i / --id instead.");
            return false;
        }

        itemId = resolvedId.Value;

        string? recordedKey = null;
        if (state != null && (state.WorkshopItemId == null || state.WorkshopItemId == itemId))
            recordedKey = WorkshopReviewContentKey.NormalizeKey(state.UploadedContentKey);

        recordedKey ??= WorkshopReviewClient.ReadUploadedContentKeyFile(
            Path.Combine(recordDir, WorkshopReviewClient.OfficialUploadedContentFileName),
            msg => Console.Error.WriteLine($"[status] warn: {msg}"));

        if (recordedKey != null)
        {
            contentKey = recordedKey;
            fromFolder = false;
            return true;
        }

        var computed = WorkshopReviewContentKey.FromIncludedFiles(modDir, metadata?.Exclude ?? []);
        if (!ValidateComputedContentKey(computed, "mod directory"))
            return false;

        contentKey = computed.Key!;
        fromFolder = true;
        return true;
    }

    private static bool TryResolveDirectContent(
        string contentDir,
        ulong? itemIdArg,
        out ulong itemId,
        out string contentKey)
    {
        itemId = 0;
        contentKey = string.Empty;

        if (itemIdArg is null or 0)
        {
            Console.Error.WriteLine("--content requires a Workshop item ID (-i / --id <id>).");
            return false;
        }

        if (!Directory.Exists(contentDir))
        {
            Console.Error.WriteLine($"Content directory does not exist: {contentDir}");
            return false;
        }

        var computed = WorkshopReviewContentKey.FromDirectory(contentDir);
        if (!ValidateComputedContentKey(computed, "content directory"))
            return false;

        itemId = itemIdArg.Value;
        contentKey = computed.Key!;
        return true;
    }

    private static ulong? ReadWorkspaceModId(string workspaceDir)
    {
        var modIdPath = Path.Combine(workspaceDir, "mod_id.txt");
        if (File.Exists(modIdPath))
        {
            var raw = File.ReadAllText(modIdPath, Encoding.UTF8).Trim();
            if (!string.IsNullOrEmpty(raw))
            {
                if (ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                    return parsed;

                Console.Error.WriteLine(
                    "Tried to read mod ID from mod_id.txt, but the text could not be parsed as a mod ID!");
                return null;
            }
        }

        var configPath = Path.Combine(workspaceDir, "workshop.json");
        if (File.Exists(configPath))
        {
            try
            {
                var metadata = WorkshopJson.Read<WorkshopMetadata>(configPath);
                if (metadata?.WorkshopItemId is > 0)
                    return metadata.WorkshopItemId;
            }
            catch
            {
                // Ignore malformed workshop.json here and fall through to missing ID error below.
            }
        }

        Console.Error.WriteLine("No mod_id.txt found in the workspace! Specify the ID using -i / --id instead.");
        return null;
    }

    private static bool ValidateComputedContentKey(ContentKeyComputeResult computed, string dirLabel)
    {
        if (computed.HasSymlink)
        {
            Console.Error.WriteLine($"The status can't be looked up because the {dirLabel} holds a symbolic link.");
            return false;
        }

        if (computed.IsEmpty || string.IsNullOrEmpty(computed.Key))
        {
            Console.Error.WriteLine($"There are no files in the {dirLabel} to check.");
            return false;
        }

        return true;
    }
}
