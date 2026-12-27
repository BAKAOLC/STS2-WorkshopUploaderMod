using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using STS2WorkshopUploader;
using STS2WorkshopUploader.Cli;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Cli;

internal static class Program
{
    public static int Main(string[] args)
    {
        RuntimeAssemblyResolver.Initialize();
        return CliEntryPoint.RunAsync(args).GetAwaiter().GetResult();
    }
}

internal static class CliEntryPoint
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<int> RunAsync(string[] args)
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);

        try
        {
            if (args.Length == 0 || IsHelp(args[0]))
            {
                WriteHelp(Console.Out);
                return 0;
            }

            if (args[0] is "--version" or "-V")
            {
                Console.WriteLine($"STS2-WorkshopUploader.Cli {Const.Version}");
                return 0;
            }

            var command = args[0].Trim().ToLowerInvariant();
            var rest = args[1..];

            return command switch
            {
                "md2bb" or "markdown-to-bbcode" or "to-bbcode" => await RunConvertAsync(rest, toBbCode: true),
                "bb2md" or "bbcode-to-markdown" or "to-markdown" => await RunConvertAsync(rest, toBbCode: false),
                "upload" => await RunUploadCommandAsync(rest),
                "status" => await RunStatusCommandAsync(rest),
                "info" => await RunInfoCommandAsync(rest),
                _ => throw new CliException($"Unknown command: {args[0]}")
            };
        }
        catch (CliException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine();
            WriteHelp(Console.Error);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[error] {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunConvertAsync(string[] args, bool toBbCode)
    {
        string? inputPath = null;
        string? outputPath = null;
        int? maxUtf8Bytes = null;
        string? stripLeadingHeading = null;
        var options = new MarkdownConversionOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (IsHelp(arg))
            {
                WriteHelp(Console.Out);
                return 0;
            }

            switch (arg)
            {
                case "-i":
                case "--input":
                    inputPath = ReadValue(args, ref i, arg);
                    break;
                case "-o":
                case "--output":
                    outputPath = ReadValue(args, ref i, arg);
                    break;
                case "--block-spacing":
                    options.BlockSpacing = ParseBlockSpacing(ReadValue(args, ref i, arg));
                    break;
                case "--soft-breaks":
                    options.SoftBreaks = ParseSoftBreaks(ReadValue(args, ref i, arg));
                    break;
                case "--inline-code":
                    options.InlineCode = ParseInlineCode(ReadValue(args, ref i, arg));
                    break;
                case "--html-bridge":
                    options.SteamBbCodeHtmlBridge = ParseBool(ReadValue(args, ref i, arg), arg);
                    break;
                case "--max-utf8-bytes":
                    maxUtf8Bytes = ParsePositiveInt(ReadValue(args, ref i, arg), arg);
                    break;
                case "--strip-leading-heading":
                    stripLeadingHeading = ReadValue(args, ref i, arg);
                    break;
                default:
                    if (!arg.StartsWith('-') && inputPath == null)
                        inputPath = arg;
                    else
                        throw new CliException($"Unexpected argument: {arg}");
                    break;
            }
        }

        var input = inputPath == null
            ? await Console.In.ReadToEndAsync()
            : await File.ReadAllTextAsync(inputPath, Encoding.UTF8);

        string output;
        if (toBbCode)
        {
            if (!string.IsNullOrWhiteSpace(stripLeadingHeading))
                input = MarkdownToSteamBbCode.StripLeadingHeading(input, stripLeadingHeading);

            if (maxUtf8Bytes.HasValue)
            {
                output = MarkdownToSteamBbCode.ConvertBounded(input, maxUtf8Bytes.Value, out var truncated, options);
                if (truncated)
                    Console.Error.WriteLine(
                        $"[md2bb] warning: output exceeded {maxUtf8Bytes.Value} UTF-8 bytes and was truncated on a Markdown boundary.");
            }
            else
            {
                output = MarkdownToSteamBbCode.Convert(input, options);
            }
        }
        else
        {
            output = SteamBbCodeToMarkdown.Convert(input, options);
        }

        if (outputPath == null)
        {
            Console.Write(output);
        }
        else
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(outputPath, output, new UTF8Encoding(false));
        }

        return 0;
    }

    private static async Task<int> RunUploadCommandAsync(string[] args)
    {
        var options = new UploadCommandOptions();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (IsHelp(arg))
            {
                WriteHelp(Console.Out);
                return 0;
            }

            switch (arg)
            {
                case "-w":
                case "--workspace":
                    options.WorkspaceDirectory = ReadValue(args, ref i, arg);
                    break;
                case "--content":
                    options.ContentDirectory = ReadValue(args, ref i, arg);
                    break;
                case "--mod-dir":
                    options.ModDirectory = ReadValue(args, ref i, arg);
                    break;
                case "-i":
                case "--id":
                case "--item-id":
                    options.ItemId = ParseItemId(ReadValue(args, ref i, arg), arg);
                    break;
                case "--create":
                    options.AllowCreate = true;
                    break;
                case "--content-only":
                    options.Mode = UploadExecutionMode.ContentOnly;
                    break;
                case "--full":
                    options.Mode = UploadExecutionMode.Full;
                    break;
                case "--metadata-only":
                    options.Mode = UploadExecutionMode.MetadataOnly;
                    break;
                case "--change-note":
                    options.ChangeNote = ReadValue(args, ref i, arg);
                    break;
                case "--change-note-file":
                    options.ChangeNoteFile = ReadValue(args, ref i, arg);
                    break;
                case "--change-note-markdown-file":
                    options.ChangeNoteFile = ReadValue(args, ref i, arg);
                    options.ChangeNoteFormat = TextInputFormat.Markdown;
                    break;
                case "--change-note-format":
                    options.ChangeNoteFormat = ParseTextFormat(ReadValue(args, ref i, arg), arg);
                    break;
                case "--max-change-note-bytes":
                    options.MaxChangeNoteUtf8Bytes = ParseNonNegativeInt(ReadValue(args, ref i, arg), arg);
                    break;
                case "--strip-leading-heading":
                    options.StripLeadingHeading = ReadValue(args, ref i, arg);
                    break;
                case "--title":
                    options.Title = ReadValue(args, ref i, arg);
                    break;
                case "--description-file":
                    options.DescriptionFile = ReadValue(args, ref i, arg);
                    break;
                case "--description-format":
                    options.DescriptionFormat = ParseTextFormat(ReadValue(args, ref i, arg), arg);
                    break;
                case "--visibility":
                    options.Visibility = ReadValue(args, ref i, arg);
                    break;
                case "--tags":
                    options.Tags = ReadValue(args, ref i, arg)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .ToList();
                    break;
                case "--preview":
                    options.PreviewFile = ReadValue(args, ref i, arg);
                    break;
                case "--min-branch":
                    options.MinBranch = ReadValue(args, ref i, arg);
                    break;
                case "--max-branch":
                    options.MaxBranch = ReadValue(args, ref i, arg);
                    break;
                case "--block-spacing":
                    options.MarkdownOptions.BlockSpacing = ParseBlockSpacing(ReadValue(args, ref i, arg));
                    options.MarkdownOptionsExplicit = true;
                    break;
                case "--soft-breaks":
                    options.MarkdownOptions.SoftBreaks = ParseSoftBreaks(ReadValue(args, ref i, arg));
                    options.MarkdownOptionsExplicit = true;
                    break;
                case "--inline-code":
                    options.MarkdownOptions.InlineCode = ParseInlineCode(ReadValue(args, ref i, arg));
                    options.MarkdownOptionsExplicit = true;
                    break;
                case "--html-bridge":
                    options.MarkdownOptions.SteamBbCodeHtmlBridge = ParseBool(ReadValue(args, ref i, arg), arg);
                    options.MarkdownOptionsExplicit = true;
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                default:
                    throw new CliException($"Unexpected argument for upload: {arg}");
            }
        }

        return await CliUploadRunner.RunUploadAsync(options);
    }

    private static async Task<int> RunStatusCommandAsync(string[] args)
    {
        var options = new StatusCommandOptions();

        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (IsHelp(arg))
                {
                    WriteHelp(Console.Out);
                    return 0;
                }

                switch (arg)
                {
                    case "-w":
                    case "--workspace":
                        options.WorkspaceDirectory = ReadValue(args, ref i, arg);
                        break;
                    case "--mod-dir":
                        options.ModDirectory = ReadValue(args, ref i, arg);
                        break;
                    case "--content":
                        options.ContentDirectory = ReadValue(args, ref i, arg);
                        break;
                    case "-i":
                    case "--id":
                    case "--item-id":
                        options.ItemId = ParseItemId(ReadValue(args, ref i, arg), arg);
                        break;
                    default:
                        throw new CliException($"Unexpected argument for status: {arg}");
                }
            }
        }
        catch (CliException ex)
        {
            // Keep exit code 1 for CLI/argument errors so exit code 2 unambiguously means Waiting.
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine();
            WriteHelp(Console.Error);
            return 1;
        }

        return await CliStatusRunner.RunStatusAsync(options);
    }

    private static async Task<int> RunInfoCommandAsync(string[] args)
    {
        ulong? itemId = null;
        string? language = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (IsHelp(arg))
            {
                WriteHelp(Console.Out);
                return 0;
            }

            switch (arg)
            {
                case "-i":
                case "--id":
                case "--item-id":
                    itemId = ParseItemId(ReadValue(args, ref i, arg), arg);
                    break;
                case "--language":
                    language = WorkshopLanguage.Normalize(ReadValue(args, ref i, arg));
                    break;
                default:
                    if (!arg.StartsWith('-') && itemId == null)
                        itemId = ParseItemId(arg, "item-id");
                    else
                        throw new CliException($"Unexpected argument for info: {arg}");
                    break;
            }
        }

        if (itemId == null)
            throw new CliException("info requires a Workshop item ID (-i / --item-id <id>).");

        return await CliUploadRunner.RunInfoAsync(itemId.Value, language);
    }

    private static string ReadValue(string[] args, ref int index, string option)
    {
        index++;
        if (index >= args.Length)
            throw new CliException($"Missing value for {option}.");
        return args[index];
    }

    private static ulong ParseItemId(string raw, string option)
    {
        if (!ulong.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
            throw new CliException($"Invalid Workshop item ID for {option}: '{raw}'.");
        return id;
    }

    private static int ParsePositiveInt(string raw, string option)
    {
        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new CliException($"Invalid positive integer for {option}: '{raw}'.");
        return value;
    }

    private static int ParseNonNegativeInt(string raw, string option)
    {
        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
            throw new CliException($"Invalid non-negative integer for {option}: '{raw}'.");
        return value;
    }

    private static bool ParseBool(string raw, string option)
    {
        if (bool.TryParse(raw.Trim(), out var value))
            return value;
        throw new CliException($"Invalid boolean for {option}: '{raw}' (expected true or false).");
    }

    private static string ParseBlockSpacing(string raw)
    {
        return raw.Trim() switch
        {
            MarkdownConversionOptions.BlockSpacingCompact => MarkdownConversionOptions.BlockSpacingCompact,
            MarkdownConversionOptions.BlockSpacingBlankLine => MarkdownConversionOptions.BlockSpacingBlankLine,
            _ => throw new CliException($"Invalid --block-spacing '{raw}'. Expected compact or blankLine.")
        };
    }

    private static string ParseSoftBreaks(string raw)
    {
        return raw.Trim() switch
        {
            MarkdownConversionOptions.SoftBreakHard => MarkdownConversionOptions.SoftBreakHard,
            MarkdownConversionOptions.SoftBreakSpace => MarkdownConversionOptions.SoftBreakSpace,
            _ => throw new CliException($"Invalid --soft-breaks '{raw}'. Expected hard or space.")
        };
    }

    private static string ParseInlineCode(string raw)
    {
        return raw.Trim() switch
        {
            MarkdownConversionOptions.InlineCodeNoparse => MarkdownConversionOptions.InlineCodeNoparse,
            MarkdownConversionOptions.InlineCodeCode => MarkdownConversionOptions.InlineCodeCode,
            _ => throw new CliException($"Invalid --inline-code '{raw}'. Expected noparse or code.")
        };
    }

    private static TextInputFormat ParseTextFormat(string raw, string option)
    {
        return raw.Trim().ToLowerInvariant() switch
        {
            "auto" => TextInputFormat.Auto,
            "md" or "markdown" => TextInputFormat.Markdown,
            "bb" or "bbcode" => TextInputFormat.BbCode,
            _ => throw new CliException($"Invalid {option} '{raw}'. Expected auto, markdown, or bbcode.")
        };
    }

    private static bool IsHelp(string value)
    {
        return value is "-h" or "--help" or "help";
    }

    private static void WriteHelp(TextWriter writer)
    {
        writer.WriteLine($"STS2-WorkshopUploader.Cli {Const.Version}");
        writer.WriteLine("Markdown <-> Steam Workshop BBCode converter and Steam Workshop CLI uploader.");
        writer.WriteLine();
        writer.WriteLine("Usage:");
        writer.WriteLine("  STS2-WorkshopUploader.Cli md2bb [input.md] [-o output.txt] [conversion options]");
        writer.WriteLine("  STS2-WorkshopUploader.Cli bb2md [input.txt] [-o output.md] [--html-bridge true|false]");
        writer.WriteLine("  STS2-WorkshopUploader.Cli upload (-w <workspace> | --content <dir> | --mod-dir <dir>) [options]");
        writer.WriteLine("  STS2-WorkshopUploader.Cli status (-w <workspace> | --mod-dir <dir> | --content <dir>) [-i <item-id>]");
        writer.WriteLine("  STS2-WorkshopUploader.Cli info -i <item-id> [--language <lang>]");
        writer.WriteLine();
        writer.WriteLine("Conversion options (matching STS2 Workshop Uploader defaults):");
        writer.WriteLine("  --block-spacing compact|blankLine   Default: compact");
        writer.WriteLine("  --soft-breaks hard|space            Default: hard");
        writer.WriteLine("  --inline-code noparse|code          Default: noparse");
        writer.WriteLine("  --html-bridge true|false            Default: true");
        writer.WriteLine("  --max-utf8-bytes <N>                Bound md2bb output on whole Markdown lines");
        writer.WriteLine("  --strip-leading-heading <Title>     Strip a matching leading heading (e.g. English)");
        writer.WriteLine();
        writer.WriteLine("Upload options:");
        writer.WriteLine("  -w, --workspace <dir>               Legacy workshop.json + content/ + mod_id.txt workspace");
        writer.WriteLine("  --content <dir>                     Direct content directory (no workshop.json needed)");
        writer.WriteLine("  --mod-dir <dir>                     Local mod directory using .sts2-workshop-uploader/");
        writer.WriteLine("  -i, --item-id <id>                  Existing Steam Workshop item ID");
        writer.WriteLine("  --create                            Allow creating a new Workshop item when no ID exists");
        writer.WriteLine("  --content-only | --full | --metadata-only");
        writer.WriteLine("  --change-note <text> | --change-note-file <path> | --change-note-markdown-file <path>");
        writer.WriteLine("  --change-note-format auto|markdown|bbcode");
        writer.WriteLine("  --max-change-note-bytes <N>         Default: 6000 (0 disables truncation)");
        writer.WriteLine("  --dry-run                           Validate and print converted payload without touching Steam");
        writer.WriteLine();
        writer.WriteLine("Status exit codes (compatible with megacrit/sts2-mod-uploader):");
        writer.WriteLine("  0 = Approved, 1 = Error, 2 = Waiting, 3 = Not approved, 4 = Not seen, 5 = Unreadable / unreachable");
    }
}

internal sealed class CliException(string message) : Exception(message);
