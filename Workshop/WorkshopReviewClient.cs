using System.Net;
using System.Text;
using HttpClient = System.Net.Http.HttpClient;

namespace STS2WorkshopUploader.Workshop;

/// <summary>
/// Pure BCL client for MegaCrit's Workshop review status service and uploaded_content.txt records.
/// Intentionally free of Godot, game, and Steamworks dependencies so both the in-game mod and standalone CLI
/// can check review status without initializing Steam or loading game assemblies.
/// </summary>
internal static class WorkshopReviewClient
{
    public const string DefaultServiceAddress = "https://modstatus.megacrit.com";
    public const string ServiceAddressVariable = "STS2_MOD_REVIEW_URL";
    public const string OfficialUploadedContentFileName = "uploaded_content.txt";

    // Matches official StatusCommand security posture: no redirects, no cookies, 10s timeout.
    private static readonly HttpClient ReviewHttpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public static Uri? ResolveServiceUri()
    {
        var address = Environment.GetEnvironmentVariable(ServiceAddressVariable);
        if (string.IsNullOrWhiteSpace(address))
            address = DefaultServiceAddress;

        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri
            : null;
    }

    public static async Task<WorkshopReviewAnswer?> QueryAsync(
        Uri service,
        ulong itemId,
        string contentKey,
        CancellationToken cancellationToken = default,
        Action<string>? warn = null)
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
            warn?.Invoke($"Could not reach review service for item {itemId}: {ex.Message}");
            return null;
        }
    }

    public static string? ReadUploadedContentKeyFile(string filePath, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            return WorkshopReviewContentKey.NormalizeKey(File.ReadAllText(filePath, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"Could not read '{filePath}': {ex.Message}");
            return null;
        }
    }

    public static void WriteUploadedContentKeyFile(string filePath, string? contentKey, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            var normalized = WorkshopReviewContentKey.NormalizeKey(contentKey);
            if (normalized == null)
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
                return;
            }

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(filePath, normalized + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warn?.Invoke($"Couldn't write {Path.GetFileName(filePath)}; status will fall back to hashing content: {ex.Message}");
        }
    }
}
