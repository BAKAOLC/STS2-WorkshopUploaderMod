using System.Collections.Concurrent;
using System.Net;
using System.Text;
using HttpClient = System.Net.Http.HttpClient;

namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopReviewService
{
    private const string DefaultServiceAddress = "https://modstatus.megacrit.com";
    private const string ServiceAddressVariable = "STS2_MOD_REVIEW_URL";
    private const string OfficialUploadedContentFileName = "uploaded_content.txt";

    private static readonly TimeSpan NotApprovedCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PendingCacheTtl = TimeSpan.FromMinutes(2);

    private static readonly ConcurrentDictionary<(ulong ItemId, string ContentKey), CachedReviewAnswer> AnswerCache =
        new();

    // Matches official StatusCommand security posture: no redirects, no cookies, 10s timeout.
    private static readonly HttpClient ReviewHttpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static WorkshopReviewCheckResult? TryReadPersistedSnapshot(string modPath, ulong itemId)
    {
        if (itemId == 0 || string.IsNullOrWhiteSpace(modPath))
            return null;

        try
        {
            var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(modPath));
            var saved = state?.LastReview;
            if (saved == null || saved.ItemId != itemId)
                return null;

            var savedKey = WorkshopReviewContentKey.NormalizeKey(saved.ContentKey);
            if (savedKey == null)
                return null;

            if (state!.WorkshopItemId == itemId)
            {
                var uploadedKey = WorkshopReviewContentKey.NormalizeKey(state.UploadedContentKey);
                if (uploadedKey != null && !string.Equals(uploadedKey, savedKey, StringComparison.Ordinal))
                    return null;
            }

            if (!Enum.TryParse<WorkshopReviewState>(saved.ReviewState, true, out var reviewState) ||
                reviewState == WorkshopReviewState.Unreadable)
                return null;

            var keySource = Enum.TryParse<WorkshopReviewKeySource>(saved.KeySource, true, out var parsedSource)
                ? parsedSource
                : WorkshopReviewKeySource.LastUpload;
            var answer = new WorkshopReviewAnswer(
                reviewState,
                saved.Rules is { Count: > 0 } ? saved.Rules.ToArray() : [],
                saved.UpdatedUtc);
            var checkedUtc = saved.CheckedUtc == default ? DateTimeOffset.UtcNow : saved.CheckedUtc;

            AnswerCache.TryAdd((itemId, savedKey), new CachedReviewAnswer(answer, checkedUtc));

            return new WorkshopReviewCheckResult(
                WorkshopReviewQueryStatus.Resolved,
                answer,
                itemId,
                savedKey,
                keySource,
                null,
                false,
                checkedUtc);
        }
        catch
        {
            return null;
        }
    }

    public static Task<WorkshopReviewCheckResult> CheckAsync(
        LocalModInfo mod,
        ulong? itemId,
        CancellationToken cancellationToken = default)
    {
        return CheckAsync(mod, itemId, forceRefresh: false, approvedOnlyCache: false, cancellationToken);
    }

    public static async Task<WorkshopReviewCheckResult> CheckAsync(
        LocalModInfo mod,
        ulong? itemId,
        bool forceRefresh,
        bool approvedOnlyCache = false,
        CancellationToken cancellationToken = default)
    {
        if (itemId is null or 0)
            return WorkshopReviewCheckResult.NotBound();

        var serviceUri = ResolveServiceUri();
        if (serviceUri == null)
            return new WorkshopReviewCheckResult(
                WorkshopReviewQueryStatus.InvalidServiceUrl,
                WorkshopReviewStatusParser.Unreadable,
                itemId,
                null,
                WorkshopReviewKeySource.None,
                null,
                false,
                DateTimeOffset.UtcNow);

        var metadata = WorkshopMetadataEditor.LoadOrCreate(mod);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(mod.Path)) ??
                    new WorkshopUploadState();

        var recordedKey = ResolveRecordedContentKey(mod, state, itemId.Value);
        var localResult = await Task.Run(
            () => WorkshopReviewContentKey.FromIncludedFiles(mod, metadata),
            cancellationToken);

        string? queryKey;
        WorkshopReviewKeySource keySource;
        if (recordedKey != null)
        {
            queryKey = recordedKey;
            keySource = WorkshopReviewKeySource.LastUpload;
        }
        else if (localResult.HasSymlink)
        {
            return new WorkshopReviewCheckResult(
                WorkshopReviewQueryStatus.SymlinkBlocked,
                WorkshopReviewStatusParser.Unreadable,
                itemId,
                null,
                WorkshopReviewKeySource.LocalContent,
                null,
                false,
                DateTimeOffset.UtcNow);
        }
        else if (localResult.Key != null)
        {
            queryKey = localResult.Key;
            keySource = WorkshopReviewKeySource.LocalContent;
        }
        else
        {
            var installedFallback = await TryComputeInstalledContentKeyAsync(itemId.Value, cancellationToken);
            if (installedFallback.HasSymlink)
                return new WorkshopReviewCheckResult(
                    WorkshopReviewQueryStatus.SymlinkBlocked,
                    WorkshopReviewStatusParser.Unreadable,
                    itemId,
                    null,
                    WorkshopReviewKeySource.InstalledWorkshopCopy,
                    null,
                    false,
                    DateTimeOffset.UtcNow);

            if (installedFallback.Key == null)
                return new WorkshopReviewCheckResult(
                    WorkshopReviewQueryStatus.NoContent,
                    WorkshopReviewStatusParser.NotSeen,
                    itemId,
                    null,
                    WorkshopReviewKeySource.None,
                    null,
                    false,
                    DateTimeOffset.UtcNow);

            queryKey = installedFallback.Key;
            keySource = WorkshopReviewKeySource.InstalledWorkshopCopy;
        }

        if (!forceRefresh)
        {
            if (TryGetReusableAnswer(state, itemId.Value, queryKey, approvedOnlyCache, out var cached))
                return new WorkshopReviewCheckResult(
                    WorkshopReviewQueryStatus.Resolved,
                    cached.Answer,
                    itemId,
                    queryKey,
                    keySource,
                    localResult.Key,
                    HasDifferentLocalContent(queryKey, localResult.Key),
                    cached.CheckedUtc);

            // If a previous check matched the installed Workshop copy while local files diverged,
            // reuse that cached review without hitting the server again.
            if (keySource == WorkshopReviewKeySource.LocalContent &&
                state.LastReview is { ItemId: var savedItemId } savedReview &&
                savedItemId == itemId.Value &&
                string.Equals(savedReview.KeySource, nameof(WorkshopReviewKeySource.InstalledWorkshopCopy),
                    StringComparison.OrdinalIgnoreCase))
            {
                var installedFallback = await TryComputeInstalledContentKeyAsync(itemId.Value, cancellationToken);
                if (installedFallback.Key != null &&
                    TryGetReusableAnswer(state, itemId.Value, installedFallback.Key, approvedOnlyCache,
                        out var installedCached))
                    return new WorkshopReviewCheckResult(
                        WorkshopReviewQueryStatus.Resolved,
                        installedCached.Answer,
                        itemId,
                        installedFallback.Key,
                        WorkshopReviewKeySource.InstalledWorkshopCopy,
                        localResult.Key,
                        HasDifferentLocalContent(installedFallback.Key, localResult.Key),
                        installedCached.CheckedUtc);
            }
        }

        var answer = await AskAsync(serviceUri, itemId.Value, queryKey, cancellationToken);
        if (answer == null)
            return new WorkshopReviewCheckResult(
                WorkshopReviewQueryStatus.Unreachable,
                WorkshopReviewStatusParser.Unreadable,
                itemId,
                queryKey,
                keySource,
                localResult.Key,
                HasDifferentLocalContent(queryKey, localResult.Key),
                DateTimeOffset.UtcNow);

        var finalKey = queryKey;
        var finalKeySource = keySource;
        var finalAnswer = answer.Value;

        // If we had no saved upload key and current local files returned NotSeen, also check the
        // Steam-installed Workshop copy in case the author has local edits after publishing.
        if (keySource == WorkshopReviewKeySource.LocalContent &&
            answer.Value.State == WorkshopReviewState.NotSeen)
        {
            var installedFallback = await TryComputeInstalledContentKeyAsync(itemId.Value, cancellationToken);
            if (installedFallback.Key != null &&
                !string.Equals(installedFallback.Key, queryKey, StringComparison.Ordinal))
            {
                WorkshopReviewAnswer? installedAnswer = null;
                if (!forceRefresh &&
                    TryGetReusableAnswer(state, itemId.Value, installedFallback.Key, approvedOnlyCache,
                        out var installedCached))
                    installedAnswer = installedCached.Answer;
                else
                    installedAnswer = await AskAsync(serviceUri, itemId.Value, installedFallback.Key,
                        cancellationToken);

                if (installedAnswer is { State: not WorkshopReviewState.NotSeen })
                {
                    finalKey = installedFallback.Key;
                    finalKeySource = WorkshopReviewKeySource.InstalledWorkshopCopy;
                    finalAnswer = installedAnswer.Value;
                }
            }
        }

        var checkedUtc = DateTimeOffset.UtcNow;
        var resolved = new WorkshopReviewCheckResult(
            WorkshopReviewQueryStatus.Resolved,
            finalAnswer,
            itemId,
            finalKey,
            finalKeySource,
            localResult.Key,
            HasDifferentLocalContent(finalKey, localResult.Key),
            checkedUtc);

        if (finalAnswer.State != WorkshopReviewState.Unreadable)
        {
            AnswerCache[(itemId.Value, finalKey)] = new CachedReviewAnswer(finalAnswer, checkedUtc);
            PersistResolvedReview(mod.Path, itemId.Value, finalKey, finalKeySource, finalAnswer, checkedUtc);
        }

        return resolved;
    }

    private static bool TryGetReusableAnswer(
        WorkshopUploadState state,
        ulong itemId,
        string contentKey,
        bool approvedOnlyCache,
        out CachedReviewAnswer cached)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        if (AnswerCache.TryGetValue((itemId, contentKey), out cached) &&
            IsReusable(cached.Answer.State, cached.CheckedUtc, nowUtc, approvedOnlyCache))
            return true;

        var saved = state.LastReview;
        if (saved != null &&
            saved.ItemId == itemId &&
            string.Equals(WorkshopReviewContentKey.NormalizeKey(saved.ContentKey), contentKey,
                StringComparison.Ordinal) &&
            Enum.TryParse<WorkshopReviewState>(saved.ReviewState, true, out var savedState) &&
            savedState != WorkshopReviewState.Unreadable)
        {
            var savedCheckedUtc = saved.CheckedUtc == default ? DateTimeOffset.MinValue : saved.CheckedUtc;
            if (IsReusable(savedState, savedCheckedUtc, nowUtc, approvedOnlyCache))
            {
                var answer = new WorkshopReviewAnswer(
                    savedState,
                    saved.Rules is { Count: > 0 } ? saved.Rules.ToArray() : [],
                    saved.UpdatedUtc);
                cached = new CachedReviewAnswer(answer, savedCheckedUtc);
                AnswerCache[(itemId, contentKey)] = cached;
                return true;
            }
        }

        cached = default;
        return false;
    }

    private static bool IsReusable(
        WorkshopReviewState state,
        DateTimeOffset checkedUtc,
        DateTimeOffset nowUtc,
        bool approvedOnlyCache)
    {
        if (state == WorkshopReviewState.Approved)
            return true;

        if (approvedOnlyCache)
            return false;

        var age = nowUtc - checkedUtc;
        if (age < TimeSpan.Zero)
            age = TimeSpan.Zero;

        return state switch
        {
            WorkshopReviewState.NotApproved => age <= NotApprovedCacheTtl,
            WorkshopReviewState.Waiting or WorkshopReviewState.NotSeen => age <= PendingCacheTtl,
            _ => false
        };
    }

    private static void PersistResolvedReview(
        string modPath,
        ulong itemId,
        string contentKey,
        WorkshopReviewKeySource keySource,
        WorkshopReviewAnswer answer,
        DateTimeOffset checkedUtc)
    {
        try
        {
            var statePath = WorkshopPaths.StateFile(modPath);
            var state = WorkshopJson.Read<WorkshopUploadState>(statePath) ?? new WorkshopUploadState();
            var next = new CachedWorkshopReviewState
            {
                ItemId = itemId,
                ContentKey = contentKey,
                KeySource = keySource.ToString(),
                ReviewState = answer.State.ToString(),
                Rules = answer.Rules.ToList(),
                UpdatedUtc = answer.Updated,
                CheckedUtc = checkedUtc
            };

            if (IsSamePersistedReview(state.LastReview, next))
                return;

            state.LastReview = next;
            WorkshopJson.Write(statePath, state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Main.Logger.Warn($"[ReviewStatus] Could not persist cached review status for '{modPath}': {ex.Message}");
        }
    }

    private static bool IsSamePersistedReview(CachedWorkshopReviewState? existing, CachedWorkshopReviewState next)
    {
        if (existing == null)
            return false;

        return existing.ItemId == next.ItemId &&
               string.Equals(existing.ContentKey, next.ContentKey, StringComparison.Ordinal) &&
               string.Equals(existing.KeySource, next.KeySource, StringComparison.Ordinal) &&
               string.Equals(existing.ReviewState, next.ReviewState, StringComparison.Ordinal) &&
               existing.UpdatedUtc == next.UpdatedUtc &&
               existing.Rules.SequenceEqual(next.Rules);
    }

    private readonly record struct CachedReviewAnswer(
        WorkshopReviewAnswer Answer,
        DateTimeOffset CheckedUtc);

    private static string? ResolveRecordedContentKey(LocalModInfo mod, WorkshopUploadState state, ulong itemId)
    {
        if (state.WorkshopItemId == null || state.WorkshopItemId == itemId)
        {
            var fromState = WorkshopReviewContentKey.NormalizeKey(state.UploadedContentKey);
            if (fromState != null)
                return fromState;
        }

        var sidecarPath = Path.Combine(WorkshopPaths.RecordDirectory(mod.Path), OfficialUploadedContentFileName);
        if (File.Exists(sidecarPath))
            try
            {
                var fromSidecar = WorkshopReviewContentKey.NormalizeKey(File.ReadAllText(sidecarPath));
                if (fromSidecar != null)
                    return fromSidecar;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Main.Logger.Warn($"[ReviewStatus] Could not read '{sidecarPath}': {ex.Message}");
            }

        return null;
    }

    private static async Task<ContentKeyComputeResult> TryComputeInstalledContentKeyAsync(
        ulong itemId,
        CancellationToken cancellationToken)
    {
        var installedPath = SteamWorkshopLookup.TryGetInstalledContentPath(itemId);
        if (string.IsNullOrWhiteSpace(installedPath) || !Directory.Exists(installedPath))
            return ContentKeyComputeResult.Empty;

        return await Task.Run(
            () => WorkshopReviewContentKey.FromDirectory(installedPath),
            cancellationToken);
    }

    private static bool HasDifferentLocalContent(string? queriedKey, string? localKey)
    {
        return queriedKey != null &&
               localKey != null &&
               !string.Equals(queriedKey, localKey, StringComparison.Ordinal);
    }

    private static Uri? ResolveServiceUri()
    {
        var address = Environment.GetEnvironmentVariable(ServiceAddressVariable);
        if (string.IsNullOrWhiteSpace(address))
            address = DefaultServiceAddress;

        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri
            : null;
    }

    private static async Task<WorkshopReviewAnswer?> AskAsync(
        Uri service,
        ulong itemId,
        string contentKey,
        CancellationToken cancellationToken)
    {
        var address = new Uri(service, $"/v1/{itemId}-{contentKey}.json");
        try
        {
            using var response = await ReviewHttpClient.GetAsync(
                address,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return WorkshopReviewStatusParser.NotSeen;

            if (response.StatusCode != HttpStatusCode.OK)
                return null;

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[WorkshopReviewStatusParser.MaxAnswerBytes + 1];
            var read = await body.ReadAtLeastAsync(
                buffer,
                buffer.Length,
                throwOnEndOfStream: false,
                cancellationToken);

            if (read > WorkshopReviewStatusParser.MaxAnswerBytes)
                return WorkshopReviewStatusParser.Unreadable;

            return WorkshopReviewStatusParser.Parse(Encoding.UTF8.GetString(buffer, 0, read), itemId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Main.Logger.Warn($"[ReviewStatus] Could not reach review service for item {itemId}: {ex.Message}");
            return null;
        }
    }
}
