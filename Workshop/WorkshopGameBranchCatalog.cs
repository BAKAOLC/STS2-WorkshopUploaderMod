using MegaCrit.Sts2.Core.Platform.Steam;
using Steamworks;

namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopGameBranchCatalog
{
    private const int BranchNameBufferSize = 256;
    private const int BranchDescriptionBufferSize = 512;

    public static IReadOnlyList<WorkshopGameBranchOption> Load()
    {
        if (!SteamInitializer.Initialized)
            return [];

        var current = GetCurrentBetaName();
        var result = new List<WorkshopGameBranchOption>();
        try
        {
            var count = SteamApps.GetNumBetas(out _, out _);
            for (var index = 0; index < count; index++)
            {
                if (!SteamApps.GetBetaInfo(
                        index,
                        out _,
                        out var buildId,
                        out var name,
                        BranchNameBufferSize,
                        out var description,
                        BranchDescriptionBufferSize) ||
                    string.IsNullOrWhiteSpace(name))
                    continue;

                result.Add(new WorkshopGameBranchOption(
                    name.Trim(),
                    FormatBranchLabel(name.Trim(), description, buildId, current),
                    string.Equals(name.Trim(), current, StringComparison.OrdinalIgnoreCase)));
            }
        }
        catch (Exception ex)
        {
            Main.Logger.Warn($"[Audit] Failed to enumerate Steam beta branches. Error={ex}");
        }

        if (!string.IsNullOrWhiteSpace(current) &&
            result.All(option => !option.Value.Equals(current, StringComparison.OrdinalIgnoreCase)))
            result.Insert(0, new WorkshopGameBranchOption(
                current,
                $"{current} (current)",
                true));

        return result
            .DistinctBy(static option => option.Value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string GetCurrentBetaName()
    {
        if (!SteamInitializer.Initialized)
            return string.Empty;

        try
        {
            return SteamApps.GetCurrentBetaName(out var name, BranchNameBufferSize)
                ? name.Trim()
                : string.Empty;
        }
        catch (Exception ex)
        {
            Main.Logger.Warn($"[Audit] Failed to read current Steam beta branch. Error={ex}");
            return string.Empty;
        }
    }

    private static string FormatBranchLabel(string name, string description, uint buildId, string current)
    {
        var label = string.IsNullOrWhiteSpace(description) ? name : $"{name} - {description.Trim()}";
        if (buildId != 0)
            label += $" ({buildId})";
        if (name.Equals(current, StringComparison.OrdinalIgnoreCase))
            label += " (current)";
        return label;
    }
}

internal sealed record WorkshopGameBranchOption(string Value, string Label, bool IsCurrent);