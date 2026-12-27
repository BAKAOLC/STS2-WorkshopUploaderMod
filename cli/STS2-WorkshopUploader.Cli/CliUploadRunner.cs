using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Steamworks;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Cli;

internal enum UploadExecutionMode
{
    Auto,
    ContentOnly,
    Full,
    MetadataOnly
}

internal enum TextInputFormat
{
    Auto,
    Markdown,
    BbCode
}

internal sealed class UploadCommandOptions
{
    public string? WorkspaceDirectory { get; set; }
    public string? ContentDirectory { get; set; }
    public string? ModDirectory { get; set; }
    public ulong? ItemId { get; set; }
    public bool AllowCreate { get; set; }
    public UploadExecutionMode Mode { get; set; } = UploadExecutionMode.Auto;
    public string? ChangeNote { get; set; }
    public string? ChangeNoteFile { get; set; }
    public TextInputFormat ChangeNoteFormat { get; set; } = TextInputFormat.Auto;
    public int MaxChangeNoteUtf8Bytes { get; set; } = 6000;
    public string? StripLeadingHeading { get; set; }
    public string? Title { get; set; }
    public string? DescriptionFile { get; set; }
    public TextInputFormat DescriptionFormat { get; set; } = TextInputFormat.Auto;
    public string? Visibility { get; set; }
    public List<string>? Tags { get; set; }
    public string? PreviewFile { get; set; }
    public string? MinBranch { get; set; }
    public string? MaxBranch { get; set; }
    public MarkdownConversionOptions MarkdownOptions { get; } = new();
    public bool MarkdownOptionsExplicit { get; set; }
    public bool DryRun { get; set; }
}

internal static class CliUploadRunner
{
    private const string RecordDirectoryName = ".sts2-workshop-uploader";
    private static readonly AppId_t Sts2AppId = new(Const.Sts2SteamAppId);

    private static readonly string[] PreviewExtensions = [".gif", ".png", ".jpg", ".jpeg"];

    public static async Task<int> RunUploadAsync(UploadCommandOptions options)
    {
        var sourceCount =
            (string.IsNullOrWhiteSpace(options.WorkspaceDirectory) ? 0 : 1) +
            (string.IsNullOrWhiteSpace(options.ContentDirectory) ? 0 : 1) +
            (string.IsNullOrWhiteSpace(options.ModDirectory) ? 0 : 1);

        if (sourceCount == 0)
            throw new CliException("Specify one upload source: --workspace, --content, or --mod-dir.");
        if (sourceCount > 1)
            throw new CliException("Specify only one upload source: --workspace, --content, or --mod-dir.");

        var resolved = ResolveInputs(options);
        try
        {
            if (resolved.EffectiveMode == UploadExecutionMode.MetadataOnly && resolved.ItemId == null)
                throw new CliException("--metadata-only requires an existing Workshop item ID.");

            if (resolved.ItemId == null && !options.AllowCreate)
                throw new CliException(
                    "No Workshop item ID was found (pass --item-id, provide mod_id.txt / workshop.workshop, or pass --create to create a new item).");

            if (resolved.Visibility != null && !SteamWorkshopOperations.TryParseVisibility(resolved.Visibility, out _))
                throw new CliException(
                    $"Invalid visibility '{resolved.Visibility}'. Use private, public, unlisted, or friends_only.");

            var includeContent = resolved.EffectiveMode != UploadExecutionMode.MetadataOnly;
            var includeMetadata = resolved.EffectiveMode is UploadExecutionMode.Full or UploadExecutionMode.MetadataOnly;

            if (includeContent)
            {
                if (string.IsNullOrWhiteSpace(resolved.ContentDirectory) || !Directory.Exists(resolved.ContentDirectory))
                    throw new CliException($"Content directory does not exist: {resolved.ContentDirectory}");

                var fileCount = Directory.EnumerateFiles(resolved.ContentDirectory, "*", SearchOption.AllDirectories)
                    .Count();
                if (fileCount == 0)
                    throw new CliException($"Content directory is empty: {resolved.ContentDirectory}");
            }

            if (includeMetadata && resolved.ItemId == null && string.IsNullOrWhiteSpace(resolved.PreviewFile))
                throw new CliException(
                    "Creating a new Workshop item requires a preview image (image.png, preview.*, or --preview).");

            if (options.DryRun)
            {
                PrintDryRun(resolved, includeContent, includeMetadata);
                return 0;
            }

            using var steam = SteamSession.Initialize(Const.Sts2SteamAppId);
            var ct = steam.CancellationToken;

            Console.WriteLine($"[upload] Logged in to Steam as '{SteamFriends.GetPersonaName()}'.");

            PublishedFileId_t item;
            if (resolved.ItemId != null)
            {
                item = new PublishedFileId_t(resolved.ItemId.Value);
                var existing = await SteamWorkshopOperations.QueryItemAsync(item, ct, returnLongDescription: false);
                if (!existing.Found)
                    throw new InvalidOperationException(
                        $"Workshop item {resolved.ItemId.Value} was not found on Steam.");
                Console.WriteLine(
                    $"[upload] Updating existing Workshop item {item.m_PublishedFileId} ('{existing.Summary?.Title ?? item.m_PublishedFileId.ToString()}').");
            }
            else
            {
                Console.WriteLine("[upload] Creating new Steam Workshop item...");
                var created = await SteamWorkshopOperations.CreateItemAsync(Sts2AppId, ct);
                item = created.m_nPublishedFileId;
                Console.WriteLine($"[upload] Created Workshop item {item.m_PublishedFileId}.");
                PersistCreatedItemId(resolved, item.m_PublishedFileId);
                if (created.m_bUserNeedsToAcceptWorkshopLegalAgreement)
                    throw new WorkshopLegalAgreementException(
                        "Steam requires accepting the Workshop Legal Agreement before publishing: https://steamcommunity.com/sharedfiles/workshoplegalagreement");
            }

            var uploadedContentKey = includeContent
                ? WorkshopReviewContentKey.FromDirectory(resolved.ContentDirectory!).Key
                : null;

            var progress = CreateConsoleProgress();
            await SubmitMainUpdateAsync(item, resolved, includeContent, includeMetadata, ct, progress);

            if (resolved.WorkspaceModIdFile != null && resolved.ItemId != item.m_PublishedFileId)
                PersistCreatedItemId(resolved, item.m_PublishedFileId);

            if (includeContent)
                PersistUploadedContentKey(resolved, item.m_PublishedFileId, uploadedContentKey);

            if (includeMetadata && resolved.Localized.Count > 0)
            {
                foreach (var (language, text) in resolved.Localized)
                {
                    Console.WriteLine($"[upload] Updating localized metadata for '{language}'...");
                    await SteamWorkshopOperations.SubmitLocalizedUpdateAsync(
                        Sts2AppId,
                        item,
                        language,
                        text,
                        ct,
                        progress,
                        msg => Console.Error.WriteLine($"[upload] warn: {msg}"));
                }
            }

            if (includeMetadata && resolved.SyncDependencies)
            {
                await SteamWorkshopOperations.SyncDependenciesAsync(
                    item,
                    resolved.Dependencies,
                    ct,
                    msg => Console.WriteLine($"[upload] {msg}"),
                    msg => Console.Error.WriteLine($"[upload] warn: {msg}"));
            }

            Console.WriteLine(
                $"[upload] Successfully uploaded Workshop item {item.m_PublishedFileId}: https://steamcommunity.com/sharedfiles/filedetails/?id={item.m_PublishedFileId}");
            if (includeContent && WorkshopReviewClient.ResolveServiceUri() != null)
            {
                if (!string.IsNullOrWhiteSpace(resolved.WorkspaceDirectory))
                {
                    Console.WriteLine("[upload] Uploads are checked before players can download them. To see how this one did, run:");
                    Console.WriteLine($"  STS2-WorkshopUploader.Cli status -w \"{resolved.WorkspaceDirectory}\"");
                }
                else if (!string.IsNullOrWhiteSpace(resolved.ModDirectory))
                {
                    Console.WriteLine("[upload] Uploads are checked before players can download them. To see how this one did, run:");
                    Console.WriteLine($"  STS2-WorkshopUploader.Cli status --mod-dir \"{resolved.ModDirectory}\"");
                }
            }
            return 0;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(resolved.TempStagingDirectory) &&
                Directory.Exists(resolved.TempStagingDirectory))
                Directory.Delete(resolved.TempStagingDirectory, recursive: true);
        }
    }

    public static async Task<int> RunInfoAsync(ulong itemId, string? language)
    {
        using var steam = SteamSession.Initialize(Const.Sts2SteamAppId);
        var query = await SteamWorkshopOperations.QueryItemAsync(
            new PublishedFileId_t(itemId),
            steam.CancellationToken,
            language: language,
            returnLongDescription: true,
            returnChildren: true);

        if (!query.Found || query.Summary == null)
        {
            Console.Error.WriteLine($"Workshop item {itemId} was not found.");
            return 1;
        }

        var item = query.Summary;
        var currentUser = SteamUser.GetSteamID().m_SteamID;
        Console.WriteLine($"Item ID:      {item.Id}");
        Console.WriteLine($"Title:        {item.Title}");
        Console.WriteLine($"Visibility:   {item.Visibility ?? "<unknown>"}");
        Console.WriteLine($"Owner:        {item.OwnerSteamId} (current user: {(item.OwnerSteamId == currentUser ? "yes" : "no")})");
        Console.WriteLine($"Tags:         {(item.Tags.Count == 0 ? "<none>" : string.Join(", ", item.Tags))}");
        Console.WriteLine($"Dependencies: {(query.Dependencies.Count == 0 ? "<none>" : string.Join(", ", query.Dependencies))}");
        Console.WriteLine($"Preview URL:  {item.PreviewUrl ?? "<none>"}");
        Console.WriteLine($"URL:          https://steamcommunity.com/sharedfiles/filedetails/?id={item.Id}");
        return 0;
    }

    private static async Task SubmitMainUpdateAsync(
        PublishedFileId_t item,
        ResolvedUpload resolved,
        bool includeContent,
        bool includeMetadata,
        CancellationToken ct,
        IProgress<WorkshopUploadProgress> progress)
    {
        var handle = SteamUGC.StartItemUpdate(Sts2AppId, item);
        var submittedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var touched = false;

        if (includeMetadata)
        {
            if (resolved.Title != null)
                Touch(SteamUGC.SetItemTitle(handle, resolved.Title), "title", "title");

            if (resolved.Description != null)
                Touch(SteamUGC.SetItemDescription(handle, resolved.Description), "description", "description");

            if (resolved.Visibility != null)
                Touch(
                    SteamUGC.SetItemVisibility(handle, SteamWorkshopOperations.ParseVisibility(resolved.Visibility)),
                    "visibility",
                    "visibility");

            if (resolved.Tags != null)
                Touch(SteamUGC.SetItemTags(handle, resolved.Tags), "tags", "tags");

            if (resolved.PreviewFile != null)
                Touch(SteamUGC.SetItemPreview(handle, resolved.PreviewFile), "preview", "preview");
        }

        if (includeContent)
        {
            Touch(SteamUGC.SetItemContent(handle, resolved.ContentDirectory!), "content", "content");
            if (includeMetadata && (!string.IsNullOrWhiteSpace(resolved.MinBranch) || !string.IsNullOrWhiteSpace(resolved.MaxBranch)))
                Touch(
                    SteamUGC.SetRequiredGameVersions(handle, resolved.MinBranch ?? "", resolved.MaxBranch ?? ""),
                    "game versions",
                    "gameVersions");
        }

        var changeNote = resolved.ChangeNote ?? string.Empty;
        if (!touched && string.IsNullOrWhiteSpace(changeNote))
        {
            Console.WriteLine("[upload] No main Workshop fields or content to submit.");
            return;
        }

        Console.WriteLine(
            $"[upload] Submitting main update (mode={resolved.EffectiveMode}, fields={string.Join(",", submittedKeys.Order(StringComparer.OrdinalIgnoreCase))}, changeNoteBytes={Encoding.UTF8.GetByteCount(changeNote)})...");
        var call = SteamUGC.SubmitItemUpdate(handle, changeNote);
        var update = await SteamWorkshopOperations.WaitForUpdateAsync(
            handle,
            call,
            ct,
            progress,
            WorkshopUploadProgressOperation.MainUpdate);

        if (update.m_eResult != EResult.k_EResultOK)
        {
            if (update.m_eResult == EResult.k_EResultTimeout &&
                await SteamWorkshopOperations.VerifyTimedOutMainUpdateAsync(
                    item,
                    resolved.Title,
                    resolved.Description,
                    resolved.Visibility,
                    resolved.Tags,
                    submittedKeys,
                    ct,
                    msg => Console.Error.WriteLine($"[upload] warn: {msg}")))
                return;

            throw new InvalidOperationException($"Workshop update failed: {update.m_eResult}");
        }

        if (update.m_bUserNeedsToAcceptWorkshopLegalAgreement)
            throw new WorkshopLegalAgreementException(
                "Steam requires accepting the Workshop Legal Agreement before publishing: https://steamcommunity.com/sharedfiles/workshoplegalagreement");

        void Touch(bool ok, string field, string key)
        {
            SteamWorkshopOperations.Ensure(ok, field);
            touched = true;
            submittedKeys.Add(key);
        }
    }

    private static IProgress<WorkshopUploadProgress> CreateConsoleProgress()
    {
        var lastLine = string.Empty;
        return new Progress<WorkshopUploadProgress>(p =>
        {
            var scope = string.IsNullOrWhiteSpace(p.Language) ? p.Operation.ToString() : $"{p.Operation}:{p.Language}";
            var line = p.BytesTotal > 0
                ? $"[upload] [{scope}] {p.Status}: {p.BytesProcessed}/{p.BytesTotal} ({(double)p.BytesProcessed / p.BytesTotal:P1})"
                : $"[upload] [{scope}] {p.Status}";
            if (string.Equals(line, lastLine, StringComparison.Ordinal))
                return;

            lastLine = line;
            Console.WriteLine(line);
        });
    }

    private static ResolvedUpload ResolveInputs(UploadCommandOptions options)
    {
        var resolved = new ResolvedUpload();
        var conversion = options.MarkdownOptions.Normalized();

        if (!string.IsNullOrWhiteSpace(options.WorkspaceDirectory))
            LoadWorkspaceSource(Path.GetFullPath(options.WorkspaceDirectory), options, conversion, resolved);
        else if (!string.IsNullOrWhiteSpace(options.ModDirectory))
            LoadModDirectorySource(Path.GetFullPath(options.ModDirectory), options, resolved, ref conversion);
        else
            LoadDirectContentSource(Path.GetFullPath(options.ContentDirectory!), resolved);

        if (options.ItemId != null)
            resolved.ItemId = options.ItemId;

        if (options.Title != null)
            resolved.Title = options.Title;

        if (!string.IsNullOrWhiteSpace(options.DescriptionFile))
        {
            var rawDesc = File.ReadAllText(options.DescriptionFile, Encoding.UTF8);
            var descFormat = options.DescriptionFormat == TextInputFormat.Auto
                ? options.DescriptionFile.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? TextInputFormat.Markdown
                    : TextInputFormat.BbCode
                : options.DescriptionFormat;
            resolved.Description = descFormat == TextInputFormat.Markdown
                ? MarkdownToSteamBbCode.Convert(rawDesc, conversion)
                : rawDesc.Trim();
        }

        if (options.Visibility != null)
            resolved.Visibility = options.Visibility;

        if (resolved.ItemId == null && resolved.Visibility == null)
            resolved.Visibility = "private";

        if (options.Tags != null)
            resolved.Tags = options.Tags;

        if (!string.IsNullOrWhiteSpace(options.PreviewFile))
        {
            var previewFull = Path.GetFullPath(options.PreviewFile);
            if (!File.Exists(previewFull))
                throw new CliException($"Preview image does not exist: {previewFull}");
            resolved.PreviewFile = previewFull;
        }

        if (options.MinBranch != null)
            resolved.MinBranch = options.MinBranch;
        if (options.MaxBranch != null)
            resolved.MaxBranch = options.MaxBranch;

        ApplyChangeNoteOverride(options, conversion, resolved);

        resolved.EffectiveMode = options.Mode != UploadExecutionMode.Auto
            ? options.Mode
            : resolved.ItemId != null
                ? UploadExecutionMode.ContentOnly
                : UploadExecutionMode.Full;

        return resolved;
    }

    private static void LoadWorkspaceSource(
        string workspaceDir,
        UploadCommandOptions options,
        MarkdownConversionOptions conversion,
        ResolvedUpload resolved)
    {
        if (!Directory.Exists(workspaceDir))
            throw new CliException($"Workshop workspace directory does not exist: {workspaceDir}");

        resolved.SourceDescription = $"workspace:{workspaceDir}";
        resolved.WorkspaceDirectory = workspaceDir;
        resolved.ContentDirectory = Path.Combine(workspaceDir, "content");
        resolved.WorkspaceModIdFile = Path.Combine(workspaceDir, "mod_id.txt");
        resolved.WorkspaceUploadedContentFile = Path.Combine(
            workspaceDir,
            WorkshopReviewClient.OfficialUploadedContentFileName);

        if (File.Exists(resolved.WorkspaceModIdFile))
        {
            var rawId = File.ReadAllText(resolved.WorkspaceModIdFile, Encoding.UTF8).Trim();
            if (!string.IsNullOrEmpty(rawId))
            {
                if (!ulong.TryParse(rawId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedId) ||
                    parsedId == 0)
                    throw new CliException($"Invalid item ID in {resolved.WorkspaceModIdFile}: '{rawId}'");
                resolved.ItemId = parsedId;
            }
        }

        var previewImage = Path.Combine(workspaceDir, "image.png");
        if (File.Exists(previewImage))
            resolved.PreviewFile = previewImage;

        var configPath = Path.Combine(workspaceDir, "workshop.json");
        if (!File.Exists(configPath))
            throw new CliException($"Workshop workspace missing workshop.json: {configPath}");

        var metadata = WorkshopJson.Read<CliWorkshopMetadata>(configPath)
            ?? throw new CliException($"Failed to parse workshop.json: {configPath}");

        var effectiveConversion = options.MarkdownOptionsExplicit
            ? conversion
            : MarkdownConversionOptions.Normalize(metadata.MarkdownConversion);

        if (resolved.ItemId == null && metadata.WorkshopItemId is > 0)
            resolved.ItemId = metadata.WorkshopItemId;

        resolved.Title = metadata.Title;
        resolved.Visibility = metadata.Visibility;
        resolved.Tags = metadata.Tags;
        if (metadata.Dependencies != null)
        {
            resolved.Dependencies = metadata.Dependencies;
            resolved.SyncDependencies = true;
        }
        resolved.MinBranch = metadata.MinBranch;
        resolved.MaxBranch = metadata.MaxBranch;

        if (!string.IsNullOrWhiteSpace(metadata.Description))
            resolved.Description = options.DescriptionFormat == TextInputFormat.Markdown
                ? MarkdownToSteamBbCode.Convert(metadata.Description, effectiveConversion)
                : metadata.Description;

        if (!string.IsNullOrWhiteSpace(metadata.ChangeNote))
            resolved.ChangeNote = metadata.ChangeNote;

        if (metadata.Localized != null)
        {
            foreach (var (langKey, localizedText) in metadata.Localized)
            {
                var language = WorkshopLanguage.Normalize(langKey);
                if (string.IsNullOrWhiteSpace(language))
                    continue;

                var desc = localizedText.Description;
                if (!string.IsNullOrWhiteSpace(desc) && options.DescriptionFormat == TextInputFormat.Markdown)
                    desc = MarkdownToSteamBbCode.Convert(desc, effectiveConversion);

                resolved.Localized[language] = new LocalizedWorkshopText
                {
                    Title = localizedText.Title,
                    Description = desc
                };
            }
        }
    }

    private static void LoadModDirectorySource(
        string modDir,
        UploadCommandOptions options,
        ResolvedUpload resolved,
        ref MarkdownConversionOptions conversion)
    {
        if (!Directory.Exists(modDir))
            throw new CliException($"Mod directory does not exist: {modDir}");

        resolved.SourceDescription = $"mod-dir:{modDir}";
        resolved.ModDirectory = modDir;
        var recordDir = Path.Combine(modDir, RecordDirectoryName);
        resolved.ModRecordDirectory = recordDir;
        var metadataPath = Path.Combine(recordDir, "workshop.workshop");
        if (!File.Exists(metadataPath))
            metadataPath = Path.Combine(recordDir, "workshop.json");

        var metadata = File.Exists(metadataPath)
            ? WorkshopJson.Read<CliWorkshopMetadata>(metadataPath) ?? new CliWorkshopMetadata()
            : new CliWorkshopMetadata();

        if (!options.MarkdownOptionsExplicit)
            conversion = MarkdownConversionOptions.Normalize(metadata.MarkdownConversion);

        resolved.ItemId = metadata.WorkshopItemId;
        resolved.Title = ReadTrimmedOptional(Path.Combine(recordDir, "title.txt")) ?? metadata.Title;
        resolved.Visibility = metadata.Visibility;
        resolved.Tags = metadata.Tags;
        if (metadata.Dependencies != null)
        {
            resolved.Dependencies = metadata.Dependencies;
            resolved.SyncDependencies = true;
        }
        resolved.MinBranch = metadata.MinBranch;
        resolved.MaxBranch = metadata.MaxBranch;

        var descMd = ReadOptional(Path.Combine(recordDir, "description.md"));
        if (!string.IsNullOrWhiteSpace(descMd))
            resolved.Description = MarkdownToSteamBbCode.Convert(descMd, conversion);
        else if (!string.IsNullOrWhiteSpace(metadata.Description))
            resolved.Description = metadata.Description;

        var noteMd = ReadOptional(Path.Combine(recordDir, "change_note.md"));
        if (!string.IsNullOrWhiteSpace(noteMd))
            resolved.ChangeNote = ConvertChangeNoteMarkdown(noteMd, options, conversion);
        else if (!string.IsNullOrWhiteSpace(metadata.ChangeNote))
            resolved.ChangeNote = metadata.ChangeNote;

        resolved.PreviewFile = FindLatestPreview(recordDir);

        var localizedRoot = Path.Combine(recordDir, "localized");
        if (Directory.Exists(localizedRoot))
        {
            foreach (var dir in Directory.EnumerateDirectories(localizedRoot))
            {
                var language = WorkshopLanguage.Normalize(Path.GetFileName(dir));
                var title = ReadTrimmedOptional(Path.Combine(dir, "title.txt"));
                var desc = ReadOptional(Path.Combine(dir, "description.md"));
                if (title == null && string.IsNullOrWhiteSpace(desc))
                    continue;

                resolved.Localized[language] = new LocalizedWorkshopText
                {
                    Title = title,
                    Description = string.IsNullOrWhiteSpace(desc)
                        ? null
                        : MarkdownToSteamBbCode.Convert(desc, conversion)
                };
            }
        }

        if (options.Mode != UploadExecutionMode.MetadataOnly)
        {
            var staging = Path.Combine(Path.GetTempPath(), $"sts2-workshop-cli-stage-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            resolved.TempStagingDirectory = staging;
            resolved.ContentDirectory = staging;
            var excludes = metadata.Exclude ?? [];

            foreach (var file in Directory.EnumerateFiles(modDir, "*", SearchOption.AllDirectories))
            {
                if (StagingBuilder.ShouldExclude(modDir, file, excludes))
                    continue;

                var rel = Path.GetRelativePath(modDir, file);
                var dest = Path.Combine(staging, rel);
                var destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrWhiteSpace(destDir))
                    Directory.CreateDirectory(destDir);
                File.Copy(file, dest, overwrite: true);
            }
        }
    }

    private static void LoadDirectContentSource(string contentDir, ResolvedUpload resolved)
    {
        if (!Directory.Exists(contentDir))
            throw new CliException($"Content directory does not exist: {contentDir}");

        resolved.SourceDescription = $"content:{contentDir}";
        resolved.ContentDirectory = contentDir;
    }

    private static void ApplyChangeNoteOverride(
        UploadCommandOptions options,
        MarkdownConversionOptions conversion,
        ResolvedUpload resolved)
    {
        if (options.ChangeNote != null && options.ChangeNoteFile != null)
            throw new CliException("Specify either --change-note or --change-note-file / --change-note-markdown-file, not both.");

        string? raw = null;
        var format = options.ChangeNoteFormat;

        if (options.ChangeNoteFile != null)
        {
            if (!File.Exists(options.ChangeNoteFile))
                throw new CliException($"Change note file does not exist: {options.ChangeNoteFile}");
            raw = File.ReadAllText(options.ChangeNoteFile, Encoding.UTF8);
            if (format == TextInputFormat.Auto)
                format = options.ChangeNoteFile.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? TextInputFormat.Markdown
                    : TextInputFormat.BbCode;
        }
        else if (options.ChangeNote != null)
        {
            raw = options.ChangeNote;
            if (format == TextInputFormat.Auto)
                format = TextInputFormat.BbCode;
        }
        else
        {
            return;
        }

        resolved.ChangeNote = format == TextInputFormat.Markdown
            ? ConvertChangeNoteMarkdown(raw, options, conversion)
            : raw.Trim();
    }

    private static string ConvertChangeNoteMarkdown(
        string markdown,
        UploadCommandOptions options,
        MarkdownConversionOptions conversion)
    {
        var input = string.IsNullOrWhiteSpace(options.StripLeadingHeading)
            ? markdown
            : MarkdownToSteamBbCode.StripLeadingHeading(markdown, options.StripLeadingHeading);

        if (options.MaxChangeNoteUtf8Bytes <= 0)
            return MarkdownToSteamBbCode.Convert(input, conversion);

        var converted = MarkdownToSteamBbCode.ConvertBounded(
            input,
            options.MaxChangeNoteUtf8Bytes,
            out var truncated,
            conversion);
        if (truncated)
            Console.Error.WriteLine(
                $"[upload] warning: Steam Workshop change note exceeded {options.MaxChangeNoteUtf8Bytes} UTF-8 bytes and was truncated on a Markdown boundary.");
        return converted;
    }

    private static void PersistCreatedItemId(ResolvedUpload resolved, ulong itemId)
    {
        if (string.IsNullOrWhiteSpace(resolved.WorkspaceModIdFile))
            return;

        File.WriteAllText(resolved.WorkspaceModIdFile, itemId.ToString(CultureInfo.InvariantCulture) + Environment.NewLine,
            new UTF8Encoding(false));
    }

    private static void PersistUploadedContentKey(ResolvedUpload resolved, ulong itemId, string? uploadedContentKey)
    {
        if (!string.IsNullOrWhiteSpace(resolved.WorkspaceUploadedContentFile))
        {
            WorkshopReviewClient.WriteUploadedContentKeyFile(
                resolved.WorkspaceUploadedContentFile,
                uploadedContentKey,
                msg => Console.Error.WriteLine($"[upload] warn: {msg}"));
        }

        if (!string.IsNullOrWhiteSpace(resolved.ModRecordDirectory))
        {
            var statePath = Path.Combine(resolved.ModRecordDirectory, "state.workshop");
            if (!File.Exists(statePath))
            {
                var legacyStatePath = Path.Combine(resolved.ModRecordDirectory, "state.json");
                if (File.Exists(legacyStatePath))
                    statePath = legacyStatePath;
            }

            try
            {
                var state = WorkshopJson.Read<WorkshopUploadState>(statePath) ?? new WorkshopUploadState();
                state.WorkshopItemId = itemId;
                state.UploadedContentKey = uploadedContentKey;
                state.LastReview = null;
                state.LastUploadedUtc = DateTimeOffset.UtcNow;
                WorkshopJson.Write(statePath, state);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[upload] warn: Couldn't update '{statePath}': {ex.Message}");
            }

            var modSidecarPath = Path.Combine(
                resolved.ModRecordDirectory,
                WorkshopReviewClient.OfficialUploadedContentFileName);
            if (File.Exists(modSidecarPath))
            {
                WorkshopReviewClient.WriteUploadedContentKeyFile(
                    modSidecarPath,
                    uploadedContentKey,
                    msg => Console.Error.WriteLine($"[upload] warn: {msg}"));
            }
        }
    }

    private static void PrintDryRun(ResolvedUpload resolved, bool includeContent, bool includeMetadata)
    {
        Console.WriteLine("[upload] DRY-RUN (no Steam calls made):");
        Console.WriteLine($"  Source:           {resolved.SourceDescription}");
        Console.WriteLine($"  Mode:             {resolved.EffectiveMode}");
        Console.WriteLine($"  Item ID:          {(resolved.ItemId?.ToString(CultureInfo.InvariantCulture) ?? "<new item>")}");

        if (includeContent && !string.IsNullOrWhiteSpace(resolved.ContentDirectory))
        {
            var files = Directory.EnumerateFiles(resolved.ContentDirectory, "*", SearchOption.AllDirectories)
                .Select(static path => new FileInfo(path))
                .ToArray();
            var totalBytes = files.Sum(static f => f.Length);
            Console.WriteLine($"  Content dir:      {resolved.ContentDirectory}");
            Console.WriteLine($"  Content payload:  {files.Length} file(s), {totalBytes:N0} bytes");
        }

        if (includeMetadata)
        {
            Console.WriteLine($"  Title:            {resolved.Title ?? "<unchanged>"}");
            Console.WriteLine($"  Visibility:       {resolved.Visibility ?? "<unchanged>"}");
            Console.WriteLine(
                $"  Tags:             {(resolved.Tags == null ? "<unchanged>" : resolved.Tags.Count == 0 ? "<none>" : string.Join(", ", resolved.Tags))}");
            Console.WriteLine($"  Preview:          {resolved.PreviewFile ?? "<unchanged>"}");
            Console.WriteLine($"  Localized count:  {resolved.Localized.Count}");
            Console.WriteLine(
                $"  Dependencies:     {(!resolved.SyncDependencies ? "<unchanged>" : resolved.Dependencies.Count == 0 ? "<none>" : string.Join(", ", resolved.Dependencies))}");
        }

        var note = resolved.ChangeNote ?? string.Empty;
        Console.WriteLine($"  ChangeNote bytes: {Encoding.UTF8.GetByteCount(note)} UTF-8 bytes");
        if (note.Length > 0)
        {
            Console.WriteLine("  --- ChangeNote (Steam BBCode) ---");
            Console.WriteLine(note);
            Console.WriteLine("  --- End ChangeNote ---");
        }
    }

    private static string? FindLatestPreview(string recordDir)
    {
        string? best = null;
        var bestWrite = DateTime.MinValue;
        foreach (var ext in PreviewExtensions)
        {
            var candidate = Path.Combine(recordDir, $"preview{ext}");
            if (!File.Exists(candidate))
                continue;

            var writeTime = File.GetLastWriteTimeUtc(candidate);
            if (best == null || writeTime > bestWrite)
            {
                best = candidate;
                bestWrite = writeTime;
            }
        }

        return best;
    }

    private static string? ReadOptional(string path)
    {
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
    }

    private static string? ReadTrimmedOptional(string path)
    {
        var text = ReadOptional(path);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private sealed class CliWorkshopMetadata
    {
        [JsonPropertyName("workshopItemId")] public ulong? WorkshopItemId { get; set; }

        [JsonPropertyName("title")] public string? Title { get; set; }

        [JsonPropertyName("description")] public string? Description { get; set; }

        [JsonPropertyName("visibility")] public string? Visibility { get; set; }

        [JsonPropertyName("changeNote")] public string? ChangeNote { get; set; }

        [JsonPropertyName("tags")] public List<string>? Tags { get; set; }

        [JsonPropertyName("dependencies")] public List<ulong>? Dependencies { get; set; }

        [JsonPropertyName("minBranch")] public string? MinBranch { get; set; }

        [JsonPropertyName("maxBranch")] public string? MaxBranch { get; set; }

        [JsonPropertyName("localized")]
        public Dictionary<string, LocalizedWorkshopText>? Localized { get; set; }

        [JsonPropertyName("exclude")] public List<string>? Exclude { get; set; }

        [JsonPropertyName("markdownConversion")]
        public MarkdownConversionOptions? MarkdownConversion { get; set; }
    }

    private sealed class ResolvedUpload
    {
        public string SourceDescription { get; set; } = string.Empty;
        public UploadExecutionMode EffectiveMode { get; set; }
        public ulong? ItemId { get; set; }
        public string? WorkspaceDirectory { get; set; }
        public string? WorkspaceModIdFile { get; set; }
        public string? WorkspaceUploadedContentFile { get; set; }
        public string? ModDirectory { get; set; }
        public string? ModRecordDirectory { get; set; }
        public string? ContentDirectory { get; set; }
        public string? TempStagingDirectory { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
        public string? Visibility { get; set; }
        public List<string>? Tags { get; set; }
        public string? PreviewFile { get; set; }
        public string? ChangeNote { get; set; }
        public string? MinBranch { get; set; }
        public string? MaxBranch { get; set; }
        public Dictionary<string, LocalizedWorkshopText> Localized { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ulong> Dependencies { get; set; } = [];
        public bool SyncDependencies { get; set; }
    }
}
