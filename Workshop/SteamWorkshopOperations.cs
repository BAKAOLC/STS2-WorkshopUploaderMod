using Steamworks;

namespace STS2WorkshopUploader.Workshop;

internal static class SteamWorkshopOperations
{
    public const int DefaultMaxAttempts = 3;
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(2);
    private const uint TagBufferSize = 256;

    public static async Task<CreateItemResult_t> CreateItemAsync(AppId_t appId, CancellationToken cancellationToken)
    {
        var call = SteamUGC.CreateItem(appId, EWorkshopFileType.k_EWorkshopFileTypeCommunity);
        using var result = new SteamCallResult<CreateItemResult_t>(call, cancellationToken);
        var create = await result.Task;
        if (create.m_eResult != EResult.k_EResultOK)
            throw new InvalidOperationException($"Failed to create workshop item: {create.m_eResult}");

        return create;
    }

    public static async Task<WorkshopItemQueryResult> QueryItemAsync(
        PublishedFileId_t item,
        CancellationToken cancellationToken,
        string? language = null,
        bool returnLongDescription = true,
        bool returnChildren = false)
    {
        var handle = SteamUGC.CreateQueryUGCDetailsRequest([item], 1);
        try
        {
            if (returnLongDescription)
                SteamUGC.SetReturnLongDescription(handle, true);
            if (returnChildren)
                SteamUGC.SetReturnChildren(handle, true);
            if (!string.IsNullOrWhiteSpace(language))
                SteamUGC.SetLanguage(handle, language);

            using var result = new SteamCallResult<SteamUGCQueryCompleted_t>(
                SteamUGC.SendQueryUGCRequest(handle),
                cancellationToken);
            var completed = await result.Task;
            if (completed.m_eResult != EResult.k_EResultOK)
                throw new InvalidOperationException($"Steam Workshop query failed: {completed.m_eResult}");

            if (completed.m_unNumResultsReturned == 0 || !SteamUGC.GetQueryUGCResult(handle, 0, out var details))
                return new WorkshopItemQueryResult(false, true, null, []);

            if (details.m_eResult == EResult.k_EResultFileNotFound)
                return new WorkshopItemQueryResult(false, true, null, []);

            if (details.m_eResult != EResult.k_EResultOK)
                throw new InvalidOperationException(
                    $"Steam Workshop item {item.m_PublishedFileId} query returned {details.m_eResult}.");

            var visibility = FormatVisibility(details.m_eVisibility);
            var tags = ReadTags(handle, 0);
            var previewUrl = ReadPreviewUrl(handle, 0);
            var summary = new WorkshopItemSummary(
                details.m_nPublishedFileId.m_PublishedFileId,
                string.IsNullOrWhiteSpace(details.m_rgchTitle)
                    ? details.m_nPublishedFileId.m_PublishedFileId.ToString()
                    : details.m_rgchTitle,
                visibility == null
                    ? $"id={details.m_nPublishedFileId.m_PublishedFileId}"
                    : $"id={details.m_nPublishedFileId.m_PublishedFileId}, visibility={visibility}",
                visibility,
                details.m_rgchDescription ?? string.Empty,
                tags,
                previewUrl,
                details.m_ulSteamIDOwner);

            var dependencies = returnChildren ? ReadChildren(handle, 0, details.m_unNumChildren) : [];
            return new WorkshopItemQueryResult(true, false, summary, dependencies);
        }
        finally
        {
            SteamUGC.ReleaseQueryUGCRequest(handle);
        }
    }

    public static async Task<List<ulong>> GetDependenciesAsync(
        PublishedFileId_t item,
        CancellationToken cancellationToken)
    {
        var handle = SteamUGC.CreateQueryUGCDetailsRequest([item], 1);
        try
        {
            SteamUGC.SetReturnChildren(handle, true);
            using var result = new SteamCallResult<SteamUGCQueryCompleted_t>(
                SteamUGC.SendQueryUGCRequest(handle),
                cancellationToken);
            var completed = await result.Task;
            if (completed.m_eResult != EResult.k_EResultOK ||
                !SteamUGC.GetQueryUGCResult(handle, 0, out var details) ||
                details.m_unNumChildren == 0)
                return [];

            return ReadChildren(handle, 0, details.m_unNumChildren);
        }
        finally
        {
            SteamUGC.ReleaseQueryUGCRequest(handle);
        }
    }

    public static async Task AddDependencyAsync(
        PublishedFileId_t item,
        ulong dependency,
        CancellationToken cancellationToken,
        Action<string>? warn = null)
    {
        await RetryResultAsync(
            () => new SteamCallResult<AddUGCDependencyResult_t>(
                SteamUGC.AddDependency(item, new PublishedFileId_t(dependency)),
                cancellationToken).Task,
            result => result.m_eResult,
            $"add dependency {dependency}",
            cancellationToken,
            warn);
    }

    public static async Task RemoveDependencyAsync(
        PublishedFileId_t item,
        ulong dependency,
        CancellationToken cancellationToken,
        Action<string>? warn = null)
    {
        await RetryResultAsync(
            () => new SteamCallResult<RemoveUGCDependencyResult_t>(
                SteamUGC.RemoveDependency(item, new PublishedFileId_t(dependency)),
                cancellationToken).Task,
            result => result.m_eResult,
            $"remove dependency {dependency}",
            cancellationToken,
            warn);
    }

    public static async Task<bool> SyncDependenciesAsync(
        PublishedFileId_t item,
        IReadOnlyCollection<ulong> desiredDependencies,
        CancellationToken cancellationToken,
        Action<string>? info = null,
        Action<string>? warn = null)
    {
        var existing = await GetDependenciesAsync(item, cancellationToken);
        var desired = desiredDependencies.Where(static id => id != 0).Distinct().ToList();
        var modified = false;

        foreach (var dependency in desired.Except(existing).ToArray())
        {
            info?.Invoke($"Adding Workshop dependency {dependency} to item {item.m_PublishedFileId}.");
            await AddDependencyAsync(item, dependency, cancellationToken, warn);
            modified = true;
        }

        foreach (var dependency in existing.Except(desired).ToArray())
        {
            info?.Invoke($"Removing Workshop dependency {dependency} from item {item.m_PublishedFileId}.");
            await RemoveDependencyAsync(item, dependency, cancellationToken, warn);
            modified = true;
        }

        return modified;
    }

    public static async Task SubmitLocalizedUpdateAsync(
        AppId_t appId,
        PublishedFileId_t item,
        string language,
        LocalizedWorkshopText text,
        CancellationToken cancellationToken,
        IProgress<WorkshopUploadProgress>? progress = null,
        Action<string>? warn = null)
    {
        if (text.Description != null && string.IsNullOrWhiteSpace(text.Title))
            throw new InvalidOperationException(
                $"Localized entry '{language}' has description without title. Include title to avoid Steam clearing it.");

        for (var attempt = 1; attempt <= DefaultMaxAttempts; attempt++)
        {
            var handle = SteamUGC.StartItemUpdate(appId, item);
            if (!SteamUGC.SetItemUpdateLanguage(handle, language))
                throw new InvalidOperationException($"Failed to set Steam update language '{language}'.");

            if (text.Title != null)
                Ensure(SteamUGC.SetItemTitle(handle, text.Title), $"localized title {language}");
            if (text.Description != null)
                Ensure(SteamUGC.SetItemDescription(handle, text.Description), $"localized description {language}");

            try
            {
                var call = SteamUGC.SubmitItemUpdate(handle, "");
                var result = await WaitForUpdateAsync(
                    handle,
                    call,
                    cancellationToken,
                    progress,
                    WorkshopUploadProgressOperation.LocalizedUpdate,
                    language);
                if (result.m_eResult == EResult.k_EResultOK)
                    return;

                if (!ShouldRetry(result.m_eResult) || attempt == DefaultMaxAttempts)
                    throw new InvalidOperationException($"Localized update '{language}' failed: {result.m_eResult}");

                warn?.Invoke(
                    $"Localized update '{language}' failed with {result.m_eResult} (attempt {attempt}/{DefaultMaxAttempts}); retrying...");
            }
            catch (IOException ex) when (attempt < DefaultMaxAttempts)
            {
                warn?.Invoke(
                    $"Localized update '{language}' hit an IO failure (attempt {attempt}/{DefaultMaxAttempts}); retrying: {ex.Message}");
            }

            await Task.Delay(DefaultRetryDelay, cancellationToken);
        }
    }

    public static async Task<bool> VerifyTimedOutMainUpdateAsync(
        PublishedFileId_t item,
        string? expectedTitle,
        string? expectedDescription,
        string? expectedVisibility,
        IReadOnlyCollection<string>? expectedTags,
        IReadOnlySet<string> submittedKeys,
        CancellationToken cancellationToken,
        Action<string>? warn = null)
    {
        if (submittedKeys.Contains("gameVersions"))
        {
            warn?.Invoke(
                $"Steam returned timeout for main Workshop update after required game versions were submitted. Steam may still commit these updates successfully, and required game versions cannot be verified through the Workshop details query. Treating update as submitted. ItemId={item.m_PublishedFileId}.");
            return true;
        }

        try
        {
            var query = await QueryItemAsync(item, cancellationToken);
            var remote = query.Summary;
            if (remote == null)
                return false;

            var checkedAny = false;

            if (submittedKeys.Contains("title") && expectedTitle != null)
            {
                checkedAny = true;
                if (!string.Equals(remote.Title, expectedTitle, StringComparison.Ordinal))
                    return false;
            }

            if (submittedKeys.Contains("description") && expectedDescription != null)
            {
                checkedAny = true;
                if (!string.Equals(remote.Description, expectedDescription, StringComparison.Ordinal))
                    return false;
            }

            if (submittedKeys.Contains("visibility") && expectedVisibility != null)
            {
                checkedAny = true;
                if (!string.Equals(remote.Visibility, expectedVisibility, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            if (submittedKeys.Contains("tags") && expectedTags != null)
            {
                checkedAny = true;
                var remoteTags = remote.Tags.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (expectedTags.Any(tag => !remoteTags.Contains(tag)))
                    return false;
            }

            if (!checkedAny)
                return false;

            warn?.Invoke(
                $"Steam returned timeout for main Workshop update, but remote metadata now matches submitted fields. Treating update as submitted. ItemId={item.m_PublishedFileId}.");
            return true;
        }
        catch (Exception ex)
        {
            warn?.Invoke(
                $"Steam returned timeout for main Workshop update and remote verification failed. ItemId={item.m_PublishedFileId}, Error={ex}");
            return false;
        }
    }

    public static async Task<SubmitItemUpdateResult_t> WaitForUpdateAsync(
        UGCUpdateHandle_t handle,
        SteamAPICall_t call,
        CancellationToken cancellationToken,
        IProgress<WorkshopUploadProgress>? progress,
        WorkshopUploadProgressOperation operation,
        string? language = null)
    {
        using var result = new SteamCallResult<SubmitItemUpdateResult_t>(call, cancellationToken);
        while (!result.Task.IsCompleted)
        {
            ReportUpdateProgress(handle, progress, operation, language);
            await Task.Delay(500, cancellationToken);
        }

        ReportUpdateProgress(handle, progress, operation, language);
        return await result.Task;
    }

    public static async Task RetryResultAsync<T>(
        Func<Task<T>> call,
        Func<T, EResult> resultSelector,
        string label,
        CancellationToken cancellationToken,
        Action<string>? warn = null)
    {
        for (var attempt = 1; attempt <= DefaultMaxAttempts; attempt++)
        {
            try
            {
                var result = await call();
                var code = resultSelector(result);
                if (code == EResult.k_EResultOK)
                    return;
                if (!ShouldRetry(code) || attempt == DefaultMaxAttempts)
                    throw new InvalidOperationException($"Failed to {label}: {code}");

                warn?.Invoke(
                    $"Failed to {label} with {code} (attempt {attempt}/{DefaultMaxAttempts}); retrying...");
            }
            catch (IOException ex) when (attempt < DefaultMaxAttempts)
            {
                warn?.Invoke(
                    $"Failed to {label} due to IO error (attempt {attempt}/{DefaultMaxAttempts}); retrying: {ex.Message}");
            }

            await Task.Delay(DefaultRetryDelay, cancellationToken);
        }

        throw new InvalidOperationException($"Failed to {label}.");
    }

    public static bool Ensure(bool ok, string field)
    {
        if (!ok)
            throw new InvalidOperationException($"Steam rejected {field} update.");
        return true;
    }

    public static ERemoteStoragePublishedFileVisibility ParseVisibility(string visibility)
    {
        if (TryParseVisibility(visibility, out var parsed))
            return parsed;

        throw new InvalidOperationException(
            $"Invalid visibility '{visibility}'. Use private, public, unlisted, or friends_only.");
    }

    public static bool TryParseVisibility(string? visibility, out ERemoteStoragePublishedFileVisibility parsed)
    {
        if (string.IsNullOrWhiteSpace(visibility))
        {
            parsed = default;
            return false;
        }

        switch (visibility.Trim().ToLowerInvariant())
        {
            case "private":
                parsed = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate;
                return true;
            case "public":
                parsed = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic;
                return true;
            case "unlisted":
                parsed = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted;
                return true;
            case "friends":
            case "friendsonly":
            case "friends_only":
                parsed = ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly;
                return true;
            default:
                parsed = default;
                return false;
        }
    }

    public static string? FormatVisibility(ERemoteStoragePublishedFileVisibility visibility)
    {
        return visibility switch
        {
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPrivate => "private",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityFriendsOnly => "friends_only",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityPublic => "public",
            ERemoteStoragePublishedFileVisibility.k_ERemoteStoragePublishedFileVisibilityUnlisted => "unlisted",
            _ => null
        };
    }

    public static WorkshopItemUpdateProgressStatus MapProgressStatus(EItemUpdateStatus status)
    {
        return status switch
        {
            EItemUpdateStatus.k_EItemUpdateStatusPreparingConfig =>
                WorkshopItemUpdateProgressStatus.PreparingConfig,
            EItemUpdateStatus.k_EItemUpdateStatusPreparingContent =>
                WorkshopItemUpdateProgressStatus.PreparingContent,
            EItemUpdateStatus.k_EItemUpdateStatusUploadingContent =>
                WorkshopItemUpdateProgressStatus.UploadingContent,
            EItemUpdateStatus.k_EItemUpdateStatusUploadingPreviewFile =>
                WorkshopItemUpdateProgressStatus.UploadingPreviewFile,
            EItemUpdateStatus.k_EItemUpdateStatusCommittingChanges =>
                WorkshopItemUpdateProgressStatus.CommittingChanges,
            _ => WorkshopItemUpdateProgressStatus.Invalid
        };
    }

    public static bool ShouldRetry(EResult result)
    {
        return result is EResult.k_EResultBusy
            or EResult.k_EResultTimeout
            or EResult.k_EResultServiceUnavailable
            or EResult.k_EResultLimitExceeded
            or EResult.k_EResultIOFailure
            or EResult.k_EResultRemoteCallFailed
            or EResult.k_EResultRateLimitExceeded;
    }

    private static void ReportUpdateProgress(
        UGCUpdateHandle_t handle,
        IProgress<WorkshopUploadProgress>? progress,
        WorkshopUploadProgressOperation operation,
        string? language)
    {
        if (progress == null)
            return;

        var status = SteamUGC.GetItemUpdateProgress(handle, out var bytesProcessed, out var bytesTotal);
        progress.Report(new WorkshopUploadProgress(
            operation,
            MapProgressStatus(status),
            bytesProcessed,
            bytesTotal,
            language));
    }

    private static List<string> ReadTags(UGCQueryHandle_t handle, uint itemIndex)
    {
        var tags = new List<string>();
        var count = SteamUGC.GetQueryUGCNumTags(handle, itemIndex);
        for (uint tagIndex = 0; tagIndex < count; tagIndex++)
            if (SteamUGC.GetQueryUGCTag(handle, itemIndex, tagIndex, out var tag, TagBufferSize) &&
                !string.IsNullOrWhiteSpace(tag))
                tags.Add(tag);

        return tags;
    }

    private static string? ReadPreviewUrl(UGCQueryHandle_t handle, uint itemIndex)
    {
        return SteamUGC.GetQueryUGCPreviewURL(handle, itemIndex, out var url, 1024) &&
               !string.IsNullOrWhiteSpace(url)
            ? url
            : null;
    }

    private static List<ulong> ReadChildren(UGCQueryHandle_t handle, uint itemIndex, uint numChildren)
    {
        if (numChildren == 0)
            return [];

        var children = new PublishedFileId_t[numChildren];
        if (!SteamUGC.GetQueryUGCChildren(handle, itemIndex, children, numChildren))
            return [];

        return children.Select(static child => child.m_PublishedFileId).Where(static id => id != 0).ToList();
    }
}

internal sealed record WorkshopItemQueryResult(
    bool Found,
    bool NotFound,
    WorkshopItemSummary? Summary,
    List<ulong> Dependencies);
