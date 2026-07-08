namespace STS2WorkshopUploader.Workshop;

internal static class WorkshopRemoteText
{
    public static string NormalizeDescriptionForFingerprint(string description, MarkdownConversionOptions options)
    {
        if (ContainsLegacyBracketEscapes(description))
            return description;

        return MarkdownToSteamBbCode.Convert(SteamBbCodeToMarkdown.Convert(description, options), options);
    }

    private static bool ContainsLegacyBracketEscapes(string description)
    {
        return description.Contains("[lb]", StringComparison.OrdinalIgnoreCase) ||
               description.Contains("[rb]", StringComparison.OrdinalIgnoreCase);
    }
}
