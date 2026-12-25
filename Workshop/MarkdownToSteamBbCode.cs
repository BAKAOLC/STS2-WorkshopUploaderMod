using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace STS2WorkshopUploader.Workshop;

internal static partial class MarkdownToSteamBbCode
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public static string Convert(string markdown, MarkdownConversionOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return string.Empty;

        var conversion = MarkdownConversionOptions.Normalize(options);
        var document = Markdown.Parse(markdown, Pipeline);
        return NormalizeLineEndings(RenderBlocks(document, conversion)).Trim();
    }

    public static string ConvertBounded(
        string markdown,
        int maxUtf8Bytes,
        MarkdownConversionOptions? options = null,
        string truncationMarker = "\n\n…")
    {
        return ConvertBounded(markdown, maxUtf8Bytes, out _, options, truncationMarker);
    }

    public static string ConvertBounded(
        string markdown,
        int maxUtf8Bytes,
        out bool truncated,
        MarkdownConversionOptions? options = null,
        string truncationMarker = "\n\n…")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxUtf8Bytes);
        truncated = false;

        if (string.IsNullOrWhiteSpace(markdown))
            return string.Empty;

        var conversion = MarkdownConversionOptions.Normalize(options);
        var converted = Convert(markdown, conversion);
        if (Encoding.UTF8.GetByteCount(converted) <= maxUtf8Bytes)
            return converted;

        truncated = true;
        var lines = NormalizeLineEndings(markdown).Split('\n');
        var low = 1;
        var high = lines.Length;
        var best = string.Empty;

        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var candidate = ConvertTruncated(string.Join('\n', lines[..middle]), conversion, truncationMarker);
            if (Encoding.UTF8.GetByteCount(candidate) <= maxUtf8Bytes)
            {
                best = candidate;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (best.Length > 0)
            return best;

        var firstLine = lines.FirstOrDefault(static line => !string.IsNullOrWhiteSpace(line)) ?? markdown;
        best = TruncateSingleLine(firstLine, maxUtf8Bytes, conversion, truncationMarker);
        if (best.Length > 0)
            return best;

        return Encoding.UTF8.GetByteCount("…") <= maxUtf8Bytes ? "…" : string.Empty;
    }

    public static string StripLeadingHeading(string markdown, string expectedTitle)
    {
        if (string.IsNullOrWhiteSpace(markdown) || string.IsNullOrWhiteSpace(expectedTitle))
            return markdown ?? string.Empty;

        var normalized = NormalizeLineEndings(markdown);
        var lines = normalized.Split('\n');
        var index = 0;
        while (index < lines.Length && string.IsNullOrWhiteSpace(lines[index]))
            index++;

        if (index >= lines.Length)
            return markdown;

        var first = lines[index].Trim();
        var hashCount = 0;
        while (hashCount < first.Length && first[hashCount] == '#')
            hashCount++;

        if (hashCount is < 1 or > 6 || hashCount >= first.Length || !char.IsWhiteSpace(first[hashCount]))
            return markdown;

        var headingText = first[hashCount..].Trim().TrimEnd('#').Trim();
        if (!headingText.Equals(expectedTitle.Trim(), StringComparison.OrdinalIgnoreCase))
            return markdown;

        index++;
        while (index < lines.Length && string.IsNullOrWhiteSpace(lines[index]))
            index++;

        return index >= lines.Length ? string.Empty : string.Join('\n', lines[index..]);
    }

    private static string ConvertTruncated(
        string markdown,
        MarkdownConversionOptions options,
        string truncationMarker)
    {
        var converted = Convert(markdown.TrimEnd(), options);
        return converted.TrimEnd() + truncationMarker;
    }

    private static string TruncateSingleLine(
        string line,
        int maxUtf8Bytes,
        MarkdownConversionOptions options,
        string truncationMarker)
    {
        var low = 0;
        var high = line.Length;
        var best = string.Empty;

        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var safeLength = middle;
            if (safeLength > 0 && safeLength < line.Length && char.IsHighSurrogate(line[safeLength - 1]))
                safeLength--;

            var candidate = ConvertTruncated(line[..safeLength], options, truncationMarker);
            if (Encoding.UTF8.GetByteCount(candidate) <= maxUtf8Bytes)
            {
                best = candidate;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best;
    }

    private static string RenderBlocks(ContainerBlock container, MarkdownConversionOptions options)
    {
        List<string> rendered = [];

        foreach (var block in container)
        {
            var text = RenderBlock(block, options);
            text = block is ThematicBreakBlock ? text.TrimEnd() : text.Trim();
            if (text.Length > 0)
                rendered.Add(text);
        }

        var separator = options.BlockSpacing == MarkdownConversionOptions.BlockSpacingBlankLine ? "\n\n" : "\n";
        return string.Join(separator, rendered);
    }

    private static string RenderBlock(Block block, MarkdownConversionOptions options)
    {
        return block switch
        {
            HeadingBlock heading => RenderHeading(heading, options),
            ParagraphBlock paragraph => RenderInline(paragraph.Inline, options),
            ListBlock list => RenderList(list, options),
            QuoteBlock quote => RenderQuote(quote, options),
            FencedCodeBlock code => RenderCodeBlock(code),
            CodeBlock code => RenderCodeBlock(code),
            ThematicBreakBlock => "\n[hr][/hr]",
            Table table => RenderTable(table, options),
            HtmlBlock html => RenderHtmlBlock(html, options),
            LeafBlock leaf => EscapeText(leaf.Lines.ToString()),
            ContainerBlock container => RenderBlocks(container, options),
            _ => string.Empty
        };
    }

    private static string RenderHeading(HeadingBlock heading, MarkdownConversionOptions options)
    {
        var content = RenderInline(heading.Inline, options).Trim();
        if (content.Length == 0)
            return string.Empty;

        if (heading.Level >= 4)
            return $"[b]{content}[/b]";

        var tag = heading.Level switch
        {
            1 => "h1",
            2 => "h2",
            _ => "h3"
        };

        return $"[{tag}]{content}[/{tag}]";
    }

    private static string RenderList(ListBlock list, MarkdownConversionOptions options)
    {
        var tag = list.IsOrdered ? "olist" : "list";
        var builder = new StringBuilder();
        builder.Append('[').Append(tag).AppendLine("]");

        foreach (var item in list)
        {
            if (item is not ListItemBlock listItem)
                continue;

            var text = RenderListItem(listItem, options);
            if (text.Length > 0)
                builder.Append("[*]").AppendLine(text);
        }

        builder.Append("[/").Append(tag).Append(']');
        return builder.ToString();
    }

    private static string RenderListItem(ListItemBlock listItem, MarkdownConversionOptions options)
    {
        List<string> parts = [];

        foreach (var child in listItem)
        {
            var text = RenderBlock(child, options).Trim();
            if (text.Length > 0)
                parts.Add(text);
        }

        return string.Join("\n", parts);
    }

    private static string RenderQuote(QuoteBlock quote, MarkdownConversionOptions options)
    {
        var content = RenderBlocks(quote, options).Trim();
        return content.Length == 0 ? string.Empty : $"[quote]\n{content}\n[/quote]";
    }

    private static string RenderCodeBlock(LeafBlock code)
    {
        return $"[code]\n{EscapeCode(code.Lines.ToString().TrimEnd())}\n[/code]";
    }

    private static string RenderTable(Table table, MarkdownConversionOptions options)
    {
        var builder = new StringBuilder();
        builder.AppendLine("[table]");

        foreach (var child in table)
        {
            if (child is not TableRow row)
                continue;

            builder.AppendLine("[tr]");
            foreach (var cellBlock in row)
            {
                var tag = row.IsHeader ? "th" : "td";
                var content = cellBlock is TableCell cell
                    ? RenderTableCell(cell, options).Trim()
                    : RenderBlock(cellBlock, options).Trim();
                builder.Append('[').Append(tag).Append(']');
                builder.Append(content);
                builder.Append("[/").Append(tag).AppendLine("]");
            }

            builder.AppendLine("[/tr]");
        }

        builder.Append("[/table]");
        return builder.ToString();
    }

    private static string RenderTableCell(TableCell cell, MarkdownConversionOptions options)
    {
        List<string> parts = [];

        foreach (var block in cell)
        {
            var text = RenderBlock(block, options).Trim();
            if (text.Length > 0)
                parts.Add(text);
        }

        return string.Join("\n", parts);
    }

    private static string RenderInline(ContainerInline? container, MarkdownConversionOptions options)
    {
        if (container == null)
            return string.Empty;

        var builder = new StringBuilder();
        var inline = container.FirstChild;

        while (inline != null)
        {
            builder.Append(RenderInline(inline, options));
            inline = inline.NextSibling;
        }

        return builder.ToString();
    }

    private static string RenderInline(Inline inline, MarkdownConversionOptions options)
    {
        return inline switch
        {
            LiteralInline literal => EscapeText(literal.Content.ToString()),
            CodeInline code => RenderInlineCode(code.Content, options),
            LineBreakInline lineBreak => RenderLineBreak(lineBreak, options),
            HtmlInline html => RenderHtmlTag(html.Tag, options),
            LinkInline { IsImage: true } image => RenderImage(image, options),
            LinkInline link => RenderLink(link, options),
            EmphasisInline emphasis => RenderEmphasis(emphasis, options),
            ContainerInline nested => RenderInline(nested, options),
            _ => EscapeText(inline.ToString() ?? string.Empty)
        };
    }

    private static string RenderImage(LinkInline image, MarkdownConversionOptions options)
    {
        if (string.IsNullOrWhiteSpace(image.Url))
            return RenderInline(image, options);

        return $"[img]{EscapeUrl(image.Url)}[/img]";
    }

    private static string RenderLink(LinkInline link, MarkdownConversionOptions options)
    {
        var label = RenderInline(link, options).Trim();
        if (string.IsNullOrWhiteSpace(link.Url))
            return $"[{label}]";

        return $"[url={EscapeUrl(link.Url)}]{label}[/url]";
    }

    private static string RenderEmphasis(EmphasisInline emphasis, MarkdownConversionOptions options)
    {
        var content = RenderInline(emphasis, options);
        return emphasis.DelimiterChar switch
        {
            '*' or '_' when emphasis.DelimiterCount >= 2 => $"[b]{content}[/b]",
            '*' or '_' => $"[i]{content}[/i]",
            '~' => $"[strike]{content}[/strike]",
            _ => content
        };
    }

    private static string RenderInlineCode(string content, MarkdownConversionOptions options)
    {
        if (options.InlineCode == MarkdownConversionOptions.InlineCodeCode)
            return $"[code]{EscapeCode(content)}[/code]";

        return content.Contains("[/noparse]", StringComparison.OrdinalIgnoreCase)
            ? EscapeText(content)
            : $"[noparse]{content}[/noparse]";
    }

    private static string RenderLineBreak(LineBreakInline lineBreak, MarkdownConversionOptions options)
    {
        return lineBreak.IsHard || options.SoftBreaks == MarkdownConversionOptions.SoftBreakHard ? "\n" : " ";
    }

    private static string RenderHtmlBlock(HtmlBlock html, MarkdownConversionOptions options)
    {
        var lines = html.Lines.Lines.Select(line => RenderHtmlTag(line.ToString(), options));
        return string.Join('\n', lines);
    }

    private static string RenderHtmlTag(string htmlTag, MarkdownConversionOptions options)
    {
        if (!options.SteamBbCodeHtmlBridge)
            return EscapeText(htmlTag);

        var empty = BbCodeHtmlTagEmptyRegex().Match(htmlTag);
        if (empty.Success)
        {
            var tag = empty.Groups[1].Value;
            var closeTag = empty.Groups[3].Value;
            if (tag.Equals(closeTag, StringComparison.OrdinalIgnoreCase))
                return RenderBbCodeOpenTag(tag, empty.Groups[2].Value) + RenderBbCodeCloseTag(closeTag);
        }

        var open = BbCodeHtmlTagOpenRegex().Match(htmlTag);
        if (open.Success)
            return RenderBbCodeOpenTag(open.Groups[1].Value, open.Groups[2].Value);

        var close = BbCodeHtmlTagCloseRegex().Match(htmlTag);
        if (close.Success)
            return RenderBbCodeCloseTag(close.Groups[1].Value);

        return EscapeText(htmlTag);
    }

    private static string RenderBbCodeOpenTag(string name, string attribute)
    {
        var tag = name.ToLowerInvariant();
        return string.IsNullOrEmpty(attribute)
            ? $"[{tag}]"
            : $"[{tag}={EscapeUrl(attribute)}]";
    }

    private static string RenderBbCodeCloseTag(string name)
    {
        return $"[/{name.ToLowerInvariant()}]";
    }

    private static string EscapeText(string text)
    {
        return EscapeBrackets(text);
    }

    private static string EscapeCode(string text)
    {
        return EscapeBrackets(text);
    }

    private static string EscapeUrl(string url)
    {
        return url
            .Replace("[", "%5B", StringComparison.Ordinal)
            .Replace("]", "%5D", StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal);
    }

    private static string EscapeBrackets(string text)
    {
        return text;
    }

    private static string NormalizeLineEndings(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    [GeneratedRegex(
        """^\s*<bbcode-([A-Za-z0-9_]+)(?:\s+bbcode\s*=\s*"([^"]*)"\s*)?>\s*</bbcode-([A-Za-z0-9_]+)\s*>\s*$""")]
    private static partial Regex BbCodeHtmlTagEmptyRegex();

    [GeneratedRegex("""^\s*<bbcode-([A-Za-z0-9_]+)(?:\s+bbcode\s*=\s*"([^"]*)"\s*)?>\s*$""")]
    private static partial Regex BbCodeHtmlTagOpenRegex();

    [GeneratedRegex("""^\s*</bbcode-([A-Za-z0-9_]+)\s*>\s*$""")]
    private static partial Regex BbCodeHtmlTagCloseRegex();
}
