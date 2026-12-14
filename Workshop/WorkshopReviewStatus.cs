using System.Globalization;
using System.Text.Json;

namespace STS2WorkshopUploader.Workshop;

internal enum WorkshopReviewState
{
    Waiting,
    Approved,
    NotApproved,
    NotSeen,
    Unreadable
}

internal enum WorkshopReviewKeySource
{
    None,
    LastUpload,
    LocalContent,
    InstalledWorkshopCopy
}

internal enum WorkshopReviewQueryStatus
{
    NotBound,
    NoContent,
    SymlinkBlocked,
    InvalidServiceUrl,
    Unreachable,
    Resolved
}

internal readonly record struct WorkshopReviewAnswer(
    WorkshopReviewState State,
    IReadOnlyList<int> Rules,
    DateTimeOffset? Updated);

internal sealed record WorkshopReviewCheckResult(
    WorkshopReviewQueryStatus QueryStatus,
    WorkshopReviewAnswer Answer,
    ulong? ItemId,
    string? ContentKey,
    WorkshopReviewKeySource KeySource,
    string? LocalContentKey,
    bool HasLocalContentChangesSinceUpload,
    DateTimeOffset CheckedUtc)
{
    public static WorkshopReviewCheckResult NotBound()
    {
        return new WorkshopReviewCheckResult(
            WorkshopReviewQueryStatus.NotBound,
            WorkshopReviewStatusParser.NotSeen,
            null,
            null,
            WorkshopReviewKeySource.None,
            null,
            false,
            DateTimeOffset.UtcNow);
    }
}

/// <summary>
/// Strictly parses untrusted JSON responses from MegaCrit's Workshop review service.
/// Mirrors megacrit/sts2-mod-uploader's ReviewStatus validation and rule catalog.
/// </summary>
internal static class WorkshopReviewStatusParser
{
    public const string RulesPageUrl = "https://megacrit.com/sts2-mod-rules/";
    public const int MaxAnswerBytes = 4096;
    private const int MaxRuleNumber = 99;

    // Matches the official megacrit/sts2-mod-uploader RuleTitles table (including rule 2 & rule 6 updates).
    private static readonly Dictionary<int, string> RuleTitleKeys = new()
    {
        [1] = "code must be in C# or GDScript (no native code)",
        [2] = "no launching any program",
        [3] = "no code that isn't included in the Workshop submission",
        [4] = "no hiding code",
        [6] = "rate limiting"
    };

    public static WorkshopReviewAnswer NotSeen => new(WorkshopReviewState.NotSeen, [], null);
    public static WorkshopReviewAnswer Unreadable => new(WorkshopReviewState.Unreadable, [], null);

    public static string? TryGetRuleTitleKey(int ruleNumber)
    {
        return RuleTitleKeys.TryGetValue(ruleNumber, out var key) ? key : null;
    }

    public static WorkshopReviewAnswer Parse(string json, ulong itemId)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("item", out var item) ||
                item.ValueKind != JsonValueKind.String ||
                !string.Equals(item.GetString(), itemId.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal) ||
                !root.TryGetProperty("state", out var state) ||
                state.ValueKind != JsonValueKind.String)
                return Unreadable;

            WorkshopReviewState? parsedState = state.GetString() switch
            {
                "waiting" => WorkshopReviewState.Waiting,
                "approved" => WorkshopReviewState.Approved,
                "not-approved" => WorkshopReviewState.NotApproved,
                _ => null
            };

            if (parsedState == null)
                return Unreadable;

            List<int> rules = [];
            if (root.TryGetProperty("rules", out var rulesElement))
            {
                if (rulesElement.ValueKind != JsonValueKind.Array)
                    return Unreadable;

                foreach (var rule in rulesElement.EnumerateArray())
                {
                    if (rule.ValueKind != JsonValueKind.Number ||
                        !rule.TryGetInt32(out var number) ||
                        number < 1 ||
                        number > MaxRuleNumber)
                        return Unreadable;

                    if (!rules.Contains(number))
                        rules.Add(number);
                }
            }

            DateTimeOffset? updated = null;
            if (root.TryGetProperty("updated", out var updatedElement))
            {
                if (updatedElement.ValueKind != JsonValueKind.String ||
                    !updatedElement.TryGetDateTimeOffset(out var parsedUpdated))
                    return Unreadable;

                updated = parsedUpdated;
            }

            rules.Sort();
            return new WorkshopReviewAnswer(parsedState.Value, rules, updated);
        }
        catch (JsonException)
        {
            return Unreadable;
        }
    }
}
