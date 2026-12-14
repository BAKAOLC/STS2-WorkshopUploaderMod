using System.Text.Json.Serialization;

namespace STS2WorkshopUploader.Workshop;

internal sealed class WorkshopUploadState
{
    [JsonPropertyName("workshopItemId")] public ulong? WorkshopItemId { get; set; }

    [JsonPropertyName("fingerprints")]
    public Dictionary<string, string> Fingerprints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("lastUploadedUtc")] public DateTimeOffset? LastUploadedUtc { get; set; }

    [JsonPropertyName("uploadedContentKey")]
    public string? UploadedContentKey { get; set; }

    [JsonPropertyName("contentFiles")]
    public Dictionary<string, ContentPackageFileState> ContentFiles { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("lastReview")]
    public CachedWorkshopReviewState? LastReview { get; set; }

    [JsonPropertyName("syncedPreviewUrl")]
    public string? SyncedPreviewUrl { get; set; }

    [JsonPropertyName("syncedPreviewFileName")]
    public string? SyncedPreviewFileName { get; set; }

    [JsonPropertyName("syncedPreviewHash")]
    public string? SyncedPreviewHash { get; set; }

    [JsonPropertyName("syncedAdditionalPreviews")]
    public List<SyncedRemotePreviewState> SyncedAdditionalPreviews { get; set; } = [];
}

internal sealed class ContentPackageFileState
{
    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;

    [JsonPropertyName("size")] public long Size { get; set; }

    [JsonPropertyName("lastWriteUtc")] public DateTimeOffset LastWriteUtc { get; set; }
}

internal sealed class CachedWorkshopReviewState
{
    [JsonPropertyName("itemId")] public ulong ItemId { get; set; }

    [JsonPropertyName("contentKey")] public string ContentKey { get; set; } = string.Empty;

    [JsonPropertyName("keySource")] public string KeySource { get; set; } = string.Empty;

    [JsonPropertyName("reviewState")] public string ReviewState { get; set; } = string.Empty;

    [JsonPropertyName("rules")] public List<int> Rules { get; set; } = [];

    [JsonPropertyName("updatedUtc")] public DateTimeOffset? UpdatedUtc { get; set; }

    [JsonPropertyName("checkedUtc")] public DateTimeOffset CheckedUtc { get; set; }
}

internal sealed class SyncedRemotePreviewState
{
    [JsonPropertyName("url")] public string Url { get; set; } = string.Empty;

    [JsonPropertyName("fileName")] public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;
}