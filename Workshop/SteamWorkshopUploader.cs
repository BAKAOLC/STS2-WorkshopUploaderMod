using MegaCrit.Sts2.Core.Platform.Steam;
using Steamworks;

namespace STS2WorkshopUploader.Workshop;

internal static class SteamWorkshopUploader
{
    private static readonly AppId_t Sts2AppId = new(Const.Sts2SteamAppId);

    public static async Task<WorkshopUploadResult> UploadAsync(
        WorkshopUploadPlan plan,
        IProgress<WorkshopUploadProgress>? progress = null)
    {
        if (!SteamInitializer.Initialized)
            throw new InvalidOperationException(
                "Steam is not initialized. Start the game through Steam and try again.");

        if (plan is { Mode: WorkshopUploadMode.MetadataOnly, HasWorkshopItem: false })
            throw new InvalidOperationException("Metadata-only upload requires an existing workshop item id.");

        var item = await ResolveWorkshopItem(plan);
        var mainUpdate = await SubmitMainUpdate(plan, item, progress);
        var uploadedFingerprintKeys = new HashSet<string>(
            mainUpdate.SubmittedFingerprintKeys,
            StringComparer.OrdinalIgnoreCase);
        uploadedFingerprintKeys.UnionWith(await SubmitLocalizedUpdates(plan, item, progress));
        if (await SyncDependencies(plan, item))
            uploadedFingerprintKeys.Add("dependencies");

        plan.State.WorkshopItemId = item.m_PublishedFileId;
        UpdateUploadedFingerprints(plan, uploadedFingerprintKeys);
        if (mainUpdate.ContentSubmitted)
        {
            plan.State.ContentFiles = CreateContentFileState(plan.ContentFiles);
            plan.State.UploadedContentKey = mainUpdate.UploadedContentKey;
            plan.State.LastReview = null;
        }

        if (uploadedFingerprintKeys.Contains("preview"))
        {
            plan.State.SyncedPreviewUrl = null;
            plan.State.SyncedPreviewFileName = null;
            plan.State.SyncedPreviewHash = null;
        }

        if (uploadedFingerprintKeys.Contains("additionalPreviews"))
            plan.State.SyncedAdditionalPreviews.Clear();
        plan.State.LastUploadedUtc = DateTimeOffset.UtcNow;
        plan.Metadata.WorkshopItemId = item.m_PublishedFileId;
        WorkshopJson.Write(WorkshopPaths.StateFile(plan.Mod.Path), plan.State);
        WorkshopJson.Write(WorkshopPaths.MetadataFile(plan.Mod.Path), plan.Metadata);

        var changed = plan.ChangedKeys.Count == 0 ? "no changed fields" : string.Join(", ", plan.ChangedKeys.Order());
        return new WorkshopUploadResult(
            $"Uploaded item {item.m_PublishedFileId}; main update: {mainUpdate.Summary}; changed: {changed}",
            mainUpdate.RequiresGameVersionConfirmation,
            mainUpdate.ContentSubmitted,
            mainUpdate.UploadedContentKey);
    }

    private static async Task<PublishedFileId_t> ResolveWorkshopItem(WorkshopUploadPlan plan)
    {
        var id = plan.Metadata.WorkshopItemId ?? plan.State.WorkshopItemId;
        if (id != null)
        {
            Main.Logger.Info($"[Audit] Using existing Workshop item. ModId={plan.Mod.Id}, ItemId={id.Value}.");
            return new PublishedFileId_t(id.Value);
        }

        Main.Logger.Info($"[Audit] Creating new Workshop item. ModId={plan.Mod.Id}.");
        var create = await SteamWorkshopOperations.CreateItemAsync(Sts2AppId, SteamInitializer.DisconnectToken);
        Main.Logger.Info(
            $"[Audit] Created new Workshop item. ModId={plan.Mod.Id}, ItemId={create.m_nPublishedFileId.m_PublishedFileId}.");
        PersistWorkshopItemBinding(plan, create.m_nPublishedFileId);
        if (create.m_bUserNeedsToAcceptWorkshopLegalAgreement)
            throw new WorkshopLegalAgreementException(
                "Steam requires the user to accept the Workshop legal agreement before uploading.");
        return create.m_nPublishedFileId;
    }

    private static void PersistWorkshopItemBinding(WorkshopUploadPlan plan, PublishedFileId_t item)
    {
        plan.State.WorkshopItemId = item.m_PublishedFileId;
        plan.Metadata.WorkshopItemId = item.m_PublishedFileId;
        WorkshopJson.Write(WorkshopPaths.StateFile(plan.Mod.Path), plan.State);
        WorkshopJson.Write(WorkshopPaths.MetadataFile(plan.Mod.Path), plan.Metadata);
        Main.Logger.Info(
            $"[Audit] Persisted Workshop item binding. ModId={plan.Mod.Id}, ItemId={item.m_PublishedFileId}.");
    }

    private static async Task<MainUpdateResult> SubmitMainUpdate(
        WorkshopUploadPlan plan,
        PublishedFileId_t item,
        IProgress<WorkshopUploadProgress>? progress)
    {
        var metadata = plan.Metadata;
        var handle = SteamUGC.StartItemUpdate(Sts2AppId, item);
        var submittedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var touched = false;
        var contentSubmitted = false;
        string? uploadedContentKey = null;

        if (metadata.Update.Title && plan.Changed("title") && metadata.Title != null)
            Touch(SteamUGC.SetItemTitle(handle, metadata.Title), "title", "title");

        if (metadata.Update.Description && plan.Changed("description") && metadata.Description != null)
            Touch(SteamUGC.SetItemDescription(handle, metadata.Description), "description", "description");

        if (metadata.Update.Visibility && plan.Changed("visibility") && metadata.Visibility != null)
            Touch(SteamUGC.SetItemVisibility(handle, SteamWorkshopOperations.ParseVisibility(metadata.Visibility)),
                "visibility", "visibility");

        if (metadata.Update.Tags && plan.Changed("tags"))
            Touch(SteamUGC.SetItemTags(handle, metadata.Tags), "tags", "tags");

        if (plan.WillUploadContent)
        {
            var stagingPath = plan.StagingPath!;
            uploadedContentKey = await Task.Run(() => WorkshopReviewContentKey.FromDirectory(stagingPath).Key);
            Touch(SteamUGC.SetItemContent(handle, stagingPath), "content", "content");
            if (ShouldUpdateGameVersions(metadata))
                Touch(
                    SteamUGC.SetRequiredGameVersions(handle, metadata.MinBranch ?? "", metadata.MaxBranch ?? ""),
                    "game versions",
                    "gameVersions");
            contentSubmitted = true;
        }

        var previewPath = WorkshopPaths.PreviewFile(plan.Mod.Path);
        if (metadata.Update.Preview && plan.Changed("preview") && File.Exists(previewPath))
        {
            WorkshopPreviewImageProcessor.EnsureUploadable(previewPath);
            Touch(SteamUGC.SetItemPreview(handle, previewPath), "preview", "preview");
        }

        if (metadata.Update.AdditionalPreviews && plan.Changed("additionalPreviews"))
        {
            await SyncAdditionalPreviews(handle, plan, item);
            Touch(true, "additional previews", "additionalPreviews");
        }

        var changelogOnly = !touched &&
                            !string.IsNullOrWhiteSpace(metadata.ChangeNote) &&
                            plan.ChangedKeys.Count > 0;
        if (!touched && !changelogOnly)
        {
            Main.Logger.Info(
                $"[Audit] Main Workshop update skipped. ItemId={item.m_PublishedFileId}, ChangedKeys={FormatKeys(plan.ChangedKeys)}.");
            return new MainUpdateResult("skipped", false, false, null,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        Main.Logger.Info(
            $"[Audit] Submitting main Workshop update. ItemId={item.m_PublishedFileId}, Touched={touched}, ChangelogOnly={changelogOnly}, ChangedKeys={FormatKeys(plan.ChangedKeys)}.");
        var call = SteamUGC.SubmitItemUpdate(handle, metadata.ChangeNote ?? "");
        var update = await SteamWorkshopOperations.WaitForUpdateAsync(
            handle,
            call,
            SteamInitializer.DisconnectToken,
            progress,
            WorkshopUploadProgressOperation.MainUpdate);
        if (update.m_eResult != EResult.k_EResultOK)
        {
            if (update.m_eResult == EResult.k_EResultTimeout &&
                await SteamWorkshopOperations.VerifyTimedOutMainUpdateAsync(
                    item,
                    metadata.Title,
                    metadata.Description,
                    metadata.Visibility,
                    metadata.Tags,
                    submittedKeys,
                    SteamInitializer.DisconnectToken,
                    msg => Main.Logger.Warn($"[Audit] {msg}")))
                return new MainUpdateResult(
                    submittedKeys.Contains("gameVersions")
                        ? "submitted; Steam returned timeout after required game versions update"
                        : "submitted; Steam returned timeout but remote metadata matches",
                    contentSubmitted,
                    submittedKeys.Contains("gameVersions"),
                    uploadedContentKey,
                    submittedKeys);

            throw new InvalidOperationException($"Workshop update failed: {update.m_eResult}");
        }

        if (update.m_bUserNeedsToAcceptWorkshopLegalAgreement)
            throw new WorkshopLegalAgreementException(
                "Steam requires the user to accept the Workshop legal agreement before this update can be published.");
        Main.Logger.Info(
            $"[Audit] Main Workshop update completed. ItemId={item.m_PublishedFileId}, Result={update.m_eResult}.");
        return new MainUpdateResult(
            changelogOnly ? "changelog submitted" : "submitted",
            contentSubmitted,
            submittedKeys.Contains("gameVersions"),
            uploadedContentKey,
            submittedKeys);

        void Touch(bool ok, string field, string key)
        {
            SteamWorkshopOperations.Ensure(ok, field);
            touched = true;
            submittedKeys.Add(key);
        }
    }

    private static async Task SyncAdditionalPreviews(
        UGCUpdateHandle_t handle,
        WorkshopUploadPlan plan,
        PublishedFileId_t item)
    {
        var existing = await SteamWorkshopLookup.GetAdditionalPreviewsAsync(item.m_PublishedFileId);
        var files = plan.Metadata.AdditionalPreviewImages
            .Select(WorkshopPaths.NormalizeAdditionalPreviewFileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(fileName => WorkshopPaths.AdditionalPreviewFile(plan.Mod.Path, fileName))
            .Where(File.Exists)
            .ToArray();

        for (var index = existing.Count - 1; index >= files.Length; index--)
            SteamWorkshopOperations.Ensure(SteamUGC.RemoveItemPreview(handle, (uint)index),
                $"remove additional preview {index + 1}");

        for (var index = 0; index < files.Length; index++)
        {
            WorkshopPreviewImageProcessor.EnsureUploadable(files[index]);
            var ok = index < existing.Count
                ? SteamUGC.UpdateItemPreviewFile(handle, (uint)index, files[index])
                : SteamUGC.AddItemPreviewFile(handle, files[index], EItemPreviewType.k_EItemPreviewType_Image);
            SteamWorkshopOperations.Ensure(ok, $"additional preview {index + 1}");
        }
    }

    private static async Task<HashSet<string>> SubmitLocalizedUpdates(
        WorkshopUploadPlan plan,
        PublishedFileId_t item,
        IProgress<WorkshopUploadProgress>? progress)
    {
        var submittedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!plan.Metadata.Update.Localized)
            return submittedKeys;

        foreach (var (language, text) in plan.Metadata.Localized)
        {
            if (!plan.Changed($"localized:{language}:title") &&
                !plan.Changed($"localized:{language}:description"))
                continue;

            await SteamWorkshopOperations.SubmitLocalizedUpdateAsync(
                Sts2AppId,
                item,
                language,
                text,
                SteamInitializer.DisconnectToken,
                progress,
                msg => Main.Logger.Warn($"[Audit] {msg}"));
            if (text.Title != null)
                submittedKeys.Add($"localized:{language}:title");
            if (text.Description != null)
                submittedKeys.Add($"localized:{language}:description");
            Main.Logger.Info(
                $"[Audit] Localized Workshop update completed. ItemId={item.m_PublishedFileId}, Language={language}.");
        }

        return submittedKeys;
    }

    private static async Task<bool> SyncDependencies(WorkshopUploadPlan plan, PublishedFileId_t item)
    {
        if (!plan.Metadata.Update.Dependencies || !plan.Changed("dependencies"))
            return false;

        await SteamWorkshopOperations.SyncDependenciesAsync(
            item,
            plan.Metadata.Dependencies,
            SteamInitializer.DisconnectToken,
            msg => Main.Logger.Info($"[Audit] {msg}"),
            msg => Main.Logger.Warn($"[Audit] {msg}"));

        return true;
    }

    private static void UpdateUploadedFingerprints(WorkshopUploadPlan plan, IEnumerable<string> uploadedKeys)
    {
        var fingerprints = new Dictionary<string, string>(plan.State.Fingerprints, StringComparer.OrdinalIgnoreCase);
        foreach (var key in uploadedKeys)
            if (plan.Fingerprints.TryGetValue(key, out var fingerprint))
                fingerprints[key] = fingerprint;

        plan.State.Fingerprints = fingerprints;
    }

    private static Dictionary<string, ContentPackageFileState> CreateContentFileState(
        IEnumerable<ContentPackageFile> files)
    {
        return files.ToDictionary(
            file => file.Path,
            file => new ContentPackageFileState
            {
                Hash = file.Hash,
                Size = file.Size,
                LastWriteUtc = file.LastWriteUtc
            },
            StringComparer.OrdinalIgnoreCase);
    }

    private static bool ShouldUpdateGameVersions(WorkshopMetadata metadata)
    {
        return metadata.Update.GameVersions &&
               (!string.IsNullOrWhiteSpace(metadata.MinBranch) ||
                !string.IsNullOrWhiteSpace(metadata.MaxBranch));
    }

    private static string FormatKeys(IEnumerable<string> keys)
    {
        var values = keys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return values.Length == 0 ? "<none>" : string.Join(",", values);
    }

    private sealed record MainUpdateResult(
        string Summary,
        bool ContentSubmitted,
        bool RequiresGameVersionConfirmation,
        string? UploadedContentKey,
        IReadOnlySet<string> SubmittedFingerprintKeys);
}

internal sealed record WorkshopUploadResult(
    string Message,
    bool RequiresGameVersionConfirmation,
    bool ContentSubmitted,
    string? UploadedContentKey);
