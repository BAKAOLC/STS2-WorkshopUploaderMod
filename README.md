# STS2 Workshop Uploader

In-game Steam Workshop manager and uploader for local Slay the Spire 2 mod workspaces.

## Overview

STS2 Workshop Uploader adds a RitsuLib settings-menu entry that opens a dedicated Workshop upload UI. It is intended for
managing local loaded or unloaded mods and publishing them to Steam Workshop without using the original external
uploader flow directly.

Core features:

- Detect local mods from the game `mods` directory.
- Bind or unbind a local mod to a Steam Workshop item.
- Create uploads for new Workshop items.
- Upload metadata only, or upload content and metadata together.
- Edit title, description, tags, visibility, dependencies, main and additional preview images (including PNG, JPG, and animated GIF previews with optional user-initiated JPG optimization), game version
  requirements, and changelog.
- Manage localized title and description files.
- Convert Markdown descriptions and changelogs to Steam BBCode.
- Compare local metadata and package file state against the stored upload baseline.
- Check MegaCrit Workshop review status (individually or in bulk across bound mods) and view [MegaCrit STS2 Mod Rules](https://megacrit.com/sts2-mod-rules/).
- Check Steam Workshop legal agreement status before uploading.
- Full in-game UI localization for all 17 languages supported by Slay the Spire 2.

## Game Version Range

Workshop item versions can be limited to Steam beta branches. New local records default to all game versions, matching
Steam's behavior when both branch boundaries are empty. The editor can enumerate the game's Steam beta branches when
Steam is initialized. Choose the earliest and latest supported versions from dropdowns; leave either side as `Any` to
keep that side of the range open. The version range is submitted only together with a content upload.

## Markdown Conversion

Workshop descriptions and changelogs are edited as Markdown and converted to Steam BBCode when metadata is saved or
uploaded. The editor stores conversion preferences per local mod record:

- Block spacing can be compact, or preserve a blank line between rendered blocks.
- Soft Markdown line breaks can be rendered as Steam line breaks, or collapsed to spaces.
- Inline code is rendered as `[noparse]...[/noparse]` by default. The legacy `[code]...[/code]` behavior remains
  available as a compatibility option.
- Horizontal rules render as `[hr][/hr]`, and Markdown headings above level 3 render as bold text because Steam only
  supports `h1`, `h2`, and `h3`.

Steam BBCode that does not have a Markdown equivalent can be written with `bbcode-` HTML tags when the HTML bridge is
enabled:

```markdown
Inline <bbcode-u>underlined text</bbcode-u>.

<bbcode-previewyoutube bbcode="tax4e4hBBZc;leftthumb"></bbcode-previewyoutube>

<bbcode-spoiler>

## Spoiler heading

**Spoiler body**

</bbcode-spoiler>
```

These tags are converted to the corresponding Steam BBCode tags, for example `[u]...[/u]`,
`[previewyoutube=tax4e4hBBZc;leftthumb][/previewyoutube]`, and `[spoiler]...[/spoiler]`.

## Requirements

- Slay the Spire 2
- Steam client running with a user that can access Steam Workshop
- RitsuLib `0.6.22` or newer

The mod manifest depends on `STS2-RitsuLib`, and the project references the `STS2.RitsuLib` NuGet package.

## Build

Build the mod and companion CLI together with:

```powershell
dotnet build .\STS2-WorkshopUploader.sln -c Release
```

Or build only the in-game mod with:

```powershell
dotnet build .\STS2-WorkshopUploader.csproj
```

By default, building the mod repacks Markdig into a single `STS2-WorkshopUploader.dll` and copies it into the configured
Slay the Spire 2 `mods` directory. The RitsuLib package also copies its runtime files when `RitsuLibDeployDir` is set.

Local machine paths can be overridden with `local.props`.

## Companion CLI (`STS2-WorkshopUploader.Cli`)

`cli/STS2-WorkshopUploader.Cli` is a standalone command-line host that directly loads the single-file repacked
`STS2-WorkshopUploader.dll` (no extra DLL split in the mod itself) and is also copied into the mod's `cli/` subfolder
without duplicating the main mod DLL or Steamworks binaries, so other mod authors can run it directly from the
installed or Steam Workshop subscribed mod folder for scripted uploads and Markdown ↔ Steam BBCode conversion.

### Running the CLI

On Windows, run the native launcher directly:

```powershell
cli\STS2-WorkshopUploader.Cli.exe md2bb input.md --strip-leading-heading English --max-utf8-bytes 6000
cli\STS2-WorkshopUploader.Cli.exe bb2md input.txt
cli\STS2-WorkshopUploader.Cli.exe upload (-w <workspace> | --content <dir> | --mod-dir <dir>) [-i <item-id>] [--full] [--dry-run]
cli\STS2-WorkshopUploader.Cli.exe status (-w <workspace> | --mod-dir <dir> | --content <dir>) [-i <item-id>]
cli\STS2-WorkshopUploader.Cli.exe info -i <item-id>
```

On macOS / Linux (or any platform with the .NET 9 runtime installed, including when the Workshop folder only ships the
Windows `.exe` host), invoke the portable `.dll` directly via `dotnet`:

```bash
dotnet cli/STS2-WorkshopUploader.Cli.dll md2bb input.md --strip-leading-heading English --max-utf8-bytes 6000
dotnet cli/STS2-WorkshopUploader.Cli.dll bb2md input.txt
dotnet cli/STS2-WorkshopUploader.Cli.dll upload --mod-dir /path/to/mod --dry-run
dotnet cli/STS2-WorkshopUploader.Cli.dll status -w /path/to/workspace
dotnet cli/STS2-WorkshopUploader.Cli.dll info -i <item-id>
```

### Upload Modes & Metadata Compatibility

- Updating an existing Workshop item defaults to `ContentOnly` mode (uploads content and change note without modifying
  store listing metadata). Pass `--full` to also update title, description, localized titles/descriptions, preview,
  tags, visibility, and dependencies, or `--metadata-only` to update metadata without uploading content.
- Creating a new item (`--create` when no item ID exists) defaults to `Full` mode and sets `visibility` to `private`
  unless explicitly specified.
- When updating an existing item with `--full` or `--metadata-only`, omitting `visibility`, `tags`, or `dependencies`
  in `workshop.json` (or `.sts2-workshop-uploader/workshop.workshop`) leaves the Workshop item's existing remote values
  unchanged (`--dry-run` shows `<unchanged>`).

### Checking Workshop Review Status (`status`)

The `status` command queries MegaCrit's Workshop review service without requiring Steam to be running, matching the
official `megacrit/sts2-mod-uploader` CLI behavior:

- After a content upload in `-w <workspace>` mode, the CLI records the uploaded content hash in `uploaded_content.txt`
  (and in `.sts2-workshop-uploader/state.workshop` for `--mod-dir`).
- `status` prefers the recorded hash and falls back to hashing `content/` (or the included mod files) when no recorded
  hash is present.
- Exit codes match the official uploader: `0` Approved, `1` local/argument error, `2` Waiting, `3` Not approved,
  `4` Not seen yet, `5` Unreadable or service unreachable.
- Set `STS2_MOD_REVIEW_URL` to override the default review service (`https://modstatus.megacrit.com`, HTTPS only).

The CLI automatically locates `../STS2-WorkshopUploader.dll` and the game's `Steamworks.NET.dll` / native Steam library
across local `mods/`, Steam Workshop (`steamapps/workshop/content/2868840/...`), Steam `libraryfolders.vdf` libraries,
and macOS `SlayTheSpire2.app/Contents/Resources/data_sts2_macos_*` app bundles. When needed, paths can be overridden
explicitly with environment variables:

- `STS2_DIR` — Slay the Spire 2 game directory (or `SlayTheSpire2.app` on macOS)
- `STS2_DATA_DIR` — Platform data directory containing `Steamworks.NET.dll`
- `STS2_WORKSHOP_UPLOADER_DLL` — Explicit path to `STS2-WorkshopUploader.dll`

## Repository

https://github.com/BAKAOLC/STS2-WorkshopUploaderMod

## Author

OLC

## License

GNU Affero General Public License v3.0 only.
