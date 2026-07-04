using System.Text.Json.Serialization;

namespace STS2WorkshopUploader.Workshop;

internal sealed class MarkdownConversionOptions
{
    public const string BlockSpacingCompact = "compact";
    public const string BlockSpacingBlankLine = "blankLine";

    public const string SoftBreakHard = "hard";
    public const string SoftBreakSpace = "space";

    public const string InlineCodeNoparse = "noparse";
    public const string InlineCodeCode = "code";

    [JsonPropertyName("blockSpacing")] public string BlockSpacing { get; set; } = BlockSpacingCompact;

    [JsonPropertyName("softBreaks")] public string SoftBreaks { get; set; } = SoftBreakHard;

    [JsonPropertyName("inlineCode")] public string InlineCode { get; set; } = InlineCodeNoparse;

    [JsonPropertyName("steamBbCodeHtmlBridge")]
    public bool SteamBbCodeHtmlBridge { get; set; } = true;

    public MarkdownConversionOptions Normalized()
    {
        return new MarkdownConversionOptions
        {
            BlockSpacing = IsBlockSpacing(BlockSpacing) ? BlockSpacing : BlockSpacingCompact,
            SoftBreaks = IsSoftBreaks(SoftBreaks) ? SoftBreaks : SoftBreakHard,
            InlineCode = IsInlineCode(InlineCode) ? InlineCode : InlineCodeNoparse,
            SteamBbCodeHtmlBridge = SteamBbCodeHtmlBridge
        };
    }

    public static MarkdownConversionOptions Normalize(MarkdownConversionOptions? options)
    {
        return (options ?? new MarkdownConversionOptions()).Normalized();
    }

    private static bool IsBlockSpacing(string value)
    {
        return value is BlockSpacingCompact or BlockSpacingBlankLine;
    }

    private static bool IsSoftBreaks(string value)
    {
        return value is SoftBreakHard or SoftBreakSpace;
    }

    private static bool IsInlineCode(string value)
    {
        return value is InlineCodeNoparse or InlineCodeCode;
    }
}