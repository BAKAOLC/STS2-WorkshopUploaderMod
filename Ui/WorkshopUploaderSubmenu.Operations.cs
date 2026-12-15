using Godot;
using MegaCrit.Sts2.Core.Platform;
using Steamworks;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Files;
using STS2RitsuLib.Ui.Shell;
using STS2RitsuLib.Ui.Shell.Theme;
using STS2RitsuLib.Ui.Toast;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopUploaderSubmenu
{
    private void ApplyMarkdownConversion(MarkdownConversionOptions? options)
    {
        var normalized = MarkdownConversionOptions.Normalize(options);
        _markdownBlockSpacing = normalized.BlockSpacing;
        _markdownSoftBreaks = normalized.SoftBreaks;
        _markdownInlineCode = normalized.InlineCode;
        _markdownSteamBbCodeHtmlBridge = normalized.SteamBbCodeHtmlBridge;
    }

    private MarkdownConversionOptions BuildMarkdownConversionOptions()
    {
        return new MarkdownConversionOptions
        {
            BlockSpacing = _markdownBlockSpacing,
            SoftBreaks = _markdownSoftBreaks,
            InlineCode = _markdownInlineCode,
            SteamBbCodeHtmlBridge = _markdownSteamBbCodeHtmlBridge
        }.Normalized();
    }

    private string FormatMarkdownConversionSummary()
    {
        return string.Join(", ",
            _markdownBlockSpacing == MarkdownConversionOptions.BlockSpacingBlankLine
                ? T("Blank line between blocks")
                : T("Compact"),
            _markdownSoftBreaks == MarkdownConversionOptions.SoftBreakSpace
                ? T("Collapse to spaces")
                : T("Render as Steam line breaks"),
            _markdownInlineCode == MarkdownConversionOptions.InlineCodeCode
                ? T("Use code")
                : T("Use noparse"));
    }

    private void SaveMarkdownConversionOptions()
    {
        if (_selected == null)
            return;

        if (_markdownSummaryLabel != null && IsInstanceValid(_markdownSummaryLabel))
        {
            _markdownSummaryLabel.Text = $"{T("Markdown conversion")}: {FormatMarkdownConversionSummary()}";
            _markdownSummaryLabel.TooltipText = _markdownSummaryLabel.Text;
        }
        SaveDraftMetadata();
        RefreshChangeState();
    }

    private static string ResolveBranchSelection(string? branch)
    {
        return BlankToNull(branch ?? string.Empty) ?? string.Empty;
    }

    private IReadOnlyList<(string Value, string Label)> GetGameBranchChoices(params string?[] savedBranches)
    {
        var choices = new List<(string Value, string Label)> { ("", T("Any")) };
        choices.AddRange(_gameBranches.Select(static branch => (branch.Value, branch.Label)));

        foreach (var branch in savedBranches.Select(branch => BlankToNull(branch ?? string.Empty)))
        {
            if (branch == null ||
                choices.Any(choice => choice.Value.Equals(branch, StringComparison.OrdinalIgnoreCase)))
                continue;

            choices.Add((branch, string.Format(T("{0} (custom)"), branch)));
        }

        return choices;
    }

    private Button CreateUploadButton(string text, WorkshopUploadMode mode, ModSettingsButtonTone tone)
    {
        var button = WorkshopUiTheme.CreateActionButton(text, () => _ = ConfirmUploadAsync(mode), tone, 0f, 34f);
        _uploadButtons.Add((button, mode));
        return button;
    }

    private async Task ConfirmUploadAsync(WorkshopUploadMode mode)
    {
        if (_selected == null)
            return;

        try
        {
            SaveMetadata();
            if (!await EnsureCanUploadAsync())
                return;

            var plan = BuildPlan(mode);
            ShowUploadConfirmModal(mode, plan);
        }
        catch (Exception ex)
        {
            Fail(T("Upload preparation failed"), ex);
        }
    }

    private string FormatDependenciesSummary(WorkshopMetadata metadata)
    {
        if (metadata.Dependencies.Count == 0)
            return T("No dependencies.");

        var names = metadata.Dependencies
            .Select(id => _dependencyTitles.TryGetValue(id, out var item) ? item.Title : id.ToString());
        return string.Join(", ", names);
    }

    private string FormatAdditionalPreviews(WorkshopMetadata metadata)
    {
        var count = metadata.AdditionalPreviewImages
            .Select(WorkshopPaths.NormalizeAdditionalPreviewFileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        return count == 0
            ? T("No additional preview images.")
            : string.Format(T("{0} additional preview image(s)."), count);
    }

    private string FormatExcludes()
    {
        var count = _excludePatterns.Count(pattern => !string.IsNullOrWhiteSpace(pattern));
        return count == 0 ? T("No exclude patterns.") : string.Format(T("{0} exclude patterns."), count);
    }

    private static string FormatBytes(long bytes)
    {
        return FormatBytes((ulong)Math.Max(0, bytes));
    }

    private static string FormatBytes(ulong bytes)
    {
        const ulong kb = 1024UL;
        const ulong mb = 1024UL * 1024UL;
        const ulong gb = 1024UL * 1024UL * 1024UL;

        if (bytes < kb)
            return $"{bytes} B";

        if (bytes < mb)
        {
            var value = Math.Min(1023.99d, bytes / (double)kb);
            return $"{value:0.##} KB";
        }

        if (bytes < gb)
        {
            var value = bytes / (double)mb;
            if (bytes > mb && value < 1.005d)
                value = 1.01d;
            else
                value = Math.Min(1023.99d, value);
            return $"{value:0.##} MB";
        }

        return $"{bytes / (double)gb:0.##} GB";
    }

    private string FormatContentFileStatus(ContentFileStatus status)
    {
        return status switch
        {
            ContentFileStatus.New => T("New"),
            ContentFileStatus.Modified => T("Modified"),
            ContentFileStatus.Unchanged => T("Unchanged"),
            ContentFileStatus.Deleted => T("Deleted"),
            _ => T("Unknown")
        };
    }

    private static ContentFileStatus ResolveContentFileStatus(
        ContentPackageFile file,
        IReadOnlyDictionary<string, ContentPackageFileState> referenceFiles)
    {
        return !referenceFiles.TryGetValue(file.Path, out var old)
            ? ContentFileStatus.New
            : string.Equals(old.Hash, file.Hash, StringComparison.OrdinalIgnoreCase) && old.Size == file.Size
                ? ContentFileStatus.Unchanged
                : ContentFileStatus.Modified;
    }

    private static string ShortHash(string hash)
    {
        return string.IsNullOrWhiteSpace(hash) ? "" : hash[..Math.Min(hash.Length, 12)];
    }

    private static void AddContentTreeFile(
        Tree tree,
        TreeItem root,
        Dictionary<string, TreeItem> directories,
        string path,
        long size,
        string hash,
        string statusText,
        ContentFileStatus status)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var parent = root;
        var currentPath = string.Empty;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            currentPath = string.IsNullOrEmpty(currentPath)
                ? segments[i]
                : $"{currentPath}/{segments[i]}";
            if (!directories.TryGetValue(currentPath, out var dir))
            {
                dir = tree.CreateItem(parent);
                dir.SetText(0, segments[i]);
                dir.Collapsed = false;
                directories[currentPath] = dir;
            }

            parent = dir;
        }

        var item = tree.CreateItem(parent);
        item.SetText(0, segments.Length == 0 ? path : segments[^1]);
        item.SetText(1, FormatBytes(size));
        item.SetText(2, ShortHash(hash));
        item.SetText(3, statusText);
        item.SetTextAlignment(1, HorizontalAlignment.Right);
        item.SetTextAlignment(2, HorizontalAlignment.Left);
        item.SetTextAlignment(3, HorizontalAlignment.Left);
        item.SetTooltipText(0, path);
        item.SetTooltipText(2, hash);

        var theme = RitsuShellTheme.Current;
        var color = status switch
        {
            ContentFileStatus.New => WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Positive),
            ContentFileStatus.Modified => WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Warning),
            ContentFileStatus.Deleted => WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Danger),
            _ => theme.Text.LabelPrimary
        };
        for (var column = 0; column < 4; column++)
            item.SetCustomColor(column, color);
    }

    private IReadOnlyList<(string Value, string Label)> GetMetadataLanguageChoices(LocalModInfo mod)
    {
        var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "english" };
        var root = WorkshopPaths.LocalizedDirectory(mod.Path);
        Directory.CreateDirectory(root);
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var language = WorkshopLanguage.Normalize(Path.GetFileName(dir));
            if (!string.IsNullOrWhiteSpace(language))
                languages.Add(language);
        }

        return languages
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(language => (language, FormatLanguageChoice(language)))
            .ToArray();
    }

    private IReadOnlyList<(string Value, string Label)> GetAddableLanguageChoices(LocalModInfo mod)
    {
        var existing = GetMetadataLanguageChoices(mod)
            .Select(choice => choice.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var choices = WorkshopTagCatalog.LanguageOptions
            .Where(option => !existing.Contains(option.Code))
            .Select(option => (option.Code, option.DisplayName))
            .ToArray();

        return choices.Length == 0 ? [(string.Empty, T("No more languages"))] : choices;
    }

    private static string FormatLanguage(string code)
    {
        var option = WorkshopTagCatalog.LanguageFor(code);
        return option == null ? code : $"{option.DisplayName} ({option.Code})";
    }

    private string FormatLanguageChoice(string code)
    {
        var label = FormatLanguage(code);
        return IsLanguageChanged(code) ? string.Format(T("{0} (changed)"), label) : label;
    }

    private bool IsLanguageChanged(string code)
    {
        if (_detectedChanges == null)
            return false;

        var language = WorkshopLanguage.Normalize(code);
        if (string.Equals(language, "english", StringComparison.OrdinalIgnoreCase))
            return _detectedChanges.Contains("title") || _detectedChanges.Contains("description");

        return _detectedChanges.Contains($"localized:{language}:title") ||
               _detectedChanges.Contains($"localized:{language}:description");
    }

    private void SelectLanguage(string language)
    {
        if (_selected == null)
            return;

        SaveCurrentLanguageText();
        _metadataLanguage = WorkshopLanguage.Normalize(language);
        _metadataLanguageSelect?.SetValue(_metadataLanguage);
        LoadLanguageText();
        RefreshChangeBadge("title");
        RefreshChangeBadge("description");
    }

    private void AddTextLanguage(string languageToAdd)
    {
        if (_selected == null)
            return;

        var language = WorkshopLanguage.Normalize(languageToAdd);
        if (string.IsNullOrWhiteSpace(language))
            return;

        SaveCurrentLanguageText();
        Directory.CreateDirectory(Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), language));
        _metadataLanguage = language;
        _metadataLanguageSelect?.SetOptions(GetMetadataLanguageChoices(_selected).ToArray(), _metadataLanguage);
        LoadLanguageText();
        RefreshChangeBadge("title");
        RefreshChangeBadge("description");
    }

    private void RemoveTextLanguage(string languageToRemove)
    {
        if (_selected == null)
            return;

        var language = WorkshopLanguage.Normalize(languageToRemove);
        if (string.IsNullOrWhiteSpace(language) ||
            string.Equals(language, "english", StringComparison.OrdinalIgnoreCase))
            return;

        var dir = Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), language);
        if (Directory.Exists(dir))
            Directory.Delete(dir, true);
        if (string.Equals(_metadataLanguage, language, StringComparison.OrdinalIgnoreCase))
        {
            _metadataLanguage = "english";
            LoadLanguageText();
        }

        _metadataLanguageSelect?.SetOptions(GetMetadataLanguageChoices(_selected).ToArray(), _metadataLanguage);
        RefreshChangeState();
    }

    private void SaveCurrentLanguageText()
    {
        if (_selected == null || _title == null || _description == null ||
            !IsInstanceValid(_title) || !IsInstanceValid(_description))
            return;

        if (string.Equals(_metadataLanguage, "english", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(WorkshopPaths.TitleFile(_selected.Path), _title.Text);
            File.WriteAllText(WorkshopPaths.DescriptionMarkdownFile(_selected.Path), _description.Text);
            return;
        }

        var dir = Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), _metadataLanguage);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, WorkshopPaths.TitleFileName), _title.Text);
        File.WriteAllText(Path.Combine(dir, WorkshopPaths.DescriptionMarkdownFileName), _description.Text);
    }

    private void LoadLanguageText()
    {
        if (_selected == null || _title == null || _description == null)
            return;

        _loadingMetadataLanguage = true;
        try
        {
            if (string.Equals(_metadataLanguage, "english", StringComparison.OrdinalIgnoreCase))
            {
                _title.Text = ReadText(WorkshopPaths.TitleFile(_selected.Path), _selected.Name);
                _description.Text = ReadText(WorkshopPaths.DescriptionMarkdownFile(_selected.Path), "");
                return;
            }

            var dir = Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), _metadataLanguage);
            _title.Text = ReadText(Path.Combine(dir, WorkshopPaths.TitleFileName), "");
            _description.Text = ReadText(Path.Combine(dir, WorkshopPaths.DescriptionMarkdownFileName), "");
        }
        finally
        {
            _loadingMetadataLanguage = false;
        }
    }

    private void SaveMetadata()
    {
        SaveDraftMetadata();
        RefreshChangeState();
        SetActivity(T("Metadata saved."), WorkshopStatusTone.Positive);
    }

    private void SaveDraftAndRefreshChangedSlots(params string[] keys)
    {
        if (_loadingMetadataLanguage || _selected == null)
            return;

        SaveDraftMetadata();
        RefreshChangedSlots(keys);
    }

    private void MarkDraftTextDirty(params string[] keys)
    {
        if (_loadingMetadataLanguage || _selected == null)
            return;

        _draftTextDirty = true;
        foreach (var key in keys)
            _draftChangedSlots.Add(key);
        RefreshChangedSlots(keys);
    }

    private void CommitDraftTextIfDirty()
    {
        if (!_draftTextDirty)
            return;

        var keys = _draftChangedSlots.ToArray();
        SaveDraftMetadata();
        RefreshChangedSlots(keys);
    }

    private void SaveDraftMetadata()
    {
        if (_selected == null)
            return;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        SaveCurrentLanguageText();
        if (_workshopId != null && IsInstanceValid(_workshopId))
            metadata.WorkshopItemId = ulong.TryParse(_workshopId.Text.Trim(), out var id) ? id : null;
        if (metadata.WorkshopItemId == null)
            WorkshopJson.Write(WorkshopPaths.StateFile(_selected.Path), new WorkshopUploadState());
        metadata.Visibility = _visibilityValue;
        metadata.Tags = _tagSelection.Order(StringComparer.OrdinalIgnoreCase).ToList();
        metadata.Exclude = _excludePatterns.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var (minBranch, maxBranch) = ResolveGameVersionRange();
        metadata.MinBranch = minBranch;
        metadata.MaxBranch = maxBranch;
        metadata.OpenWorkshopAfterUpload = _autoOpenWorkshopAfterUpload;
        metadata.MarkdownConversion = BuildMarkdownConversionOptions();
        metadata.Update.Title = IsChecked("title");
        metadata.Update.Description = IsChecked("description");
        metadata.Update.Visibility = IsChecked("visibility");
        metadata.Update.Tags = IsChecked("tags");
        metadata.Update.Dependencies = IsChecked("dependencies");
        metadata.Update.GameVersions = true;
        metadata.Update.Preview = IsChecked("preview");
        metadata.Update.AdditionalPreviews = IsChecked("additionalPreviews");
        metadata.Update.Content = IsChecked("content");
        metadata.Update.ForceContent = _forceContentUpload;
        metadata.Update.Localized = IsChecked("title") || IsChecked("description");
        WorkshopJson.Write(WorkshopPaths.MetadataFile(_selected.Path), metadata);
        if (_changeNote != null && IsInstanceValid(_changeNote))
            File.WriteAllText(WorkshopPaths.ChangeNoteMarkdownFile(_selected.Path), _changeNote.Text);
        _draftTextDirty = false;
        _draftChangedSlots.Clear();
    }

    private async Task RefreshUploadPermissionAsync(bool forceRefresh = false)
    {
        if (_selected == null)
            return;

        var serial = ++_permissionCheckSerial;
        var itemId = ResolveCurrentWorkshopItemId();
        if (itemId is null or 0)
        {
            _canUploadBoundItem = true;
            _permissionDetailText = T("No bound Workshop item. Uploading content will create a new item.");
            _headerPermissionPill?.SetState(T("New item"), WorkshopStatusTone.Info, _permissionDetailText);
            UpdateUploadPermissionControls();
            return;
        }

        if (!forceRefresh && _permissionCache.TryGetValue(itemId.Value, out var cachedPermission))
        {
            ApplyUploadPermission(cachedPermission);
            return;
        }

        _canUploadBoundItem = false;
        _permissionDetailText = T("Checking Workshop edit permission...");
        _headerPermissionPill?.SetState(T("Permission: ..."), WorkshopStatusTone.Neutral, _permissionDetailText);
        UpdateUploadPermissionControls();

        try
        {
            var permission = await SteamWorkshopLookup.GetEditPermissionAsync(itemId.Value);
            _permissionCache[itemId.Value] = permission;
            if (serial != _permissionCheckSerial)
                return;

            ApplyUploadPermission(permission);
        }
        catch (Exception ex)
        {
            if (serial != _permissionCheckSerial)
                return;

            _canUploadBoundItem = false;
            _permissionDetailText = string.Format(T("Workshop edit permission check failed: {0}"), ex.Message);
            _headerPermissionPill?.SetState(T("Permission error"), WorkshopStatusTone.Danger, _permissionDetailText);
            UpdateUploadPermissionControls();
        }
    }

    private async Task<bool> EnsureCanUploadAsync()
    {
        if (!await EnsureWorkshopLegalAgreementAcceptedAsync())
            return false;

        var itemId = ResolveCurrentWorkshopItemId();
        if (itemId is null or 0)
            return true;

        try
        {
            var permission = await SteamWorkshopLookup.GetEditPermissionAsync(itemId.Value);
            _permissionCache[itemId.Value] = permission;
            ApplyUploadPermission(permission);
            return true;
        }
        catch (Exception ex)
        {
            _canUploadBoundItem = false;
            _permissionDetailText = string.Format(T("Workshop edit permission check failed: {0}"), ex.Message);
            _headerPermissionPill?.SetState(T("Permission error"), WorkshopStatusTone.Danger, _permissionDetailText);
            UpdateUploadPermissionControls();
            Main.Logger.Error($"[Audit] Workshop edit permission check failed. ItemId={itemId.Value}, Error={ex}");
            ShowErrorToast(T("Upload failed. See log for details."), T("Upload failed"));
            return false;
        }
    }

    private void ApplyUploadPermission(WorkshopEditPermission permission)
    {
        _canUploadBoundItem = true;
        _permissionDetailText = permission.IsOwner
            ? T("Current Steam account owns this Workshop item and can edit it.")
            : T(
                "Current Steam account is not the item owner. If it has collaborator edit permission, Steam will verify it during upload.");
        _headerPermissionPill?.SetState(
            permission.IsOwner ? T("Owner") : T("Collaborator?"),
            permission.IsOwner ? WorkshopStatusTone.Positive : WorkshopStatusTone.Warning,
            _permissionDetailText);
        UpdateUploadPermissionControls();
    }

    private async Task<bool> EnsureWorkshopLegalAgreementAcceptedAsync()
    {
        try
        {
            var status = await SteamWorkshopLookup.GetWorkshopLegalAgreementStatusAsync();
            if (status.CheckUnavailable)
            {
                SetActivity(T(
                    "Steam Workshop legal agreement status could not be checked. Continuing; Steam will report if acceptance is required."));
                UpdateUploadPermissionControls();
                Main.Logger.Warn("[Audit] Workshop legal agreement precheck is unavailable; continuing upload.");
                return true;
            }

            if (status is { Accepted: true, NeedsAction: false })
                return true;

            var opened = TryShowWorkshopLegalAgreement();
            _canUploadBoundItem = true;
            var blockedMessage = T(
                "Steam Workshop legal agreement must be accepted before uploading. Reopen this screen after accepting it.");
            SetActivity(blockedMessage, WorkshopStatusTone.Warning);
            _headerPermissionPill?.SetState(T("Agreement required"), WorkshopStatusTone.Danger, blockedMessage);
            UpdateUploadPermissionControls();
            ShowErrorToast(FormatWorkshopLegalAgreementOpenResult(opened), T("Upload blocked"));
            return false;
        }
        catch (Exception ex)
        {
            var opened = TryShowWorkshopLegalAgreement();
            var message = opened != WorkshopLegalAgreementOpenResult.Failed
                ? FormatWorkshopLegalAgreementOpenResult(opened)
                : string.Format(T("Workshop legal agreement check failed: {0}"), ex.Message);
            SetActivity(message, WorkshopStatusTone.Danger);
            UpdateUploadPermissionControls();
            Main.Logger.Error($"[Audit] Workshop legal agreement check failed. Error={ex}");
            ShowErrorToast(
                opened != WorkshopLegalAgreementOpenResult.Failed
                    ? FormatWorkshopLegalAgreementOpenResult(opened)
                    : T("Upload failed. See log for details."),
                opened != WorkshopLegalAgreementOpenResult.Failed ? T("Upload blocked") : T("Upload failed"));
            return false;
        }
    }

    private static WorkshopLegalAgreementOpenResult TryShowWorkshopLegalAgreement()
    {
        try
        {
            if (SteamWorkshopLookup.ShowWorkshopLegalAgreement())
                return WorkshopLegalAgreementOpenResult.SteamOverlay;
        }
        catch (Exception ex)
        {
            Main.Logger.Warn($"[Audit] Failed to open Workshop legal agreement in Steam Overlay. Error={ex}");
        }

        try
        {
            OpenExternalUrl(WorkshopLegalAgreementUrl);
            return WorkshopLegalAgreementOpenResult.ExternalBrowser;
        }
        catch (Exception ex)
        {
            Main.Logger.Error($"[Audit] Failed to open Workshop legal agreement via PlatformUtil. Error={ex}");
        }

        return WorkshopLegalAgreementOpenResult.Failed;
    }

    private string FormatWorkshopLegalAgreementOpenResult(
        WorkshopLegalAgreementOpenResult result,
        bool again = false)
    {
        return result switch
        {
            WorkshopLegalAgreementOpenResult.SteamOverlay => again
                ? T("Steam opened the Workshop legal agreement. Accept it before uploading again.")
                : T("Steam opened the Workshop legal agreement. Accept it before uploading."),
            WorkshopLegalAgreementOpenResult.ExternalBrowser =>
                T(
                    "Opened the Workshop legal agreement in your browser. Accept it with the same Steam account before uploading."),
            _ => T(
                "Could not open the Workshop legal agreement in your browser or the Steam Overlay. Open the agreement page manually and accept it with the same Steam account.")
        };
    }

    private void UpdateUploadPermissionControls()
    {
        var hasItem = ResolveCurrentWorkshopItemId() is > 0;
        foreach (var (button, mode) in _uploadButtons)
        {
            if (!IsInstanceValid(button))
                continue;

            button.Disabled = !_canUploadBoundItem || (mode == WorkshopUploadMode.MetadataOnly && !hasItem);
        }
    }

    private async Task UploadAsync(WorkshopUploadMode mode)
    {
        if (_selected == null)
            return;

        var selectedPath = _selected.Path;
        try
        {
            _taskOverlay.Begin(mode == WorkshopUploadMode.Full
                ? T("Uploading content and info")
                : T("Uploading info"));
            SetBusy(true);
            _taskOverlay.UpdateProgress(T("Saving metadata..."),
                T("Writing the current form values before building the upload request."), 8);
            SaveMetadata();
            SetBusy(true);
            SetActivity(T("Preparing upload..."));
            _taskOverlay.UpdateProgress(T("Preparing upload..."),
                mode == WorkshopUploadMode.Full
                    ? T("Building the filtered content package and calculating changed metadata.")
                    : T("Calculating changed metadata and language entries."),
                24);
            var plan = BuildPlan(mode);
            Main.Logger.Info(
                $"[Audit] Upload started. ModId={plan.Mod.Id}, Mode={plan.Mode}, ItemId={(plan.Metadata.WorkshopItemId ?? plan.State.WorkshopItemId)?.ToString() ?? "<new>"}, ChangedKeys={FormatKeys(plan.ChangedKeys)}, StagingPath={plan.StagingPath ?? "<none>"}.");
            SetBusy(true);
            SetActivity(mode == WorkshopUploadMode.MetadataOnly
                ? T("Submitting metadata to Steam Workshop...")
                : T("Submitting content and metadata to Steam Workshop..."));
            _taskOverlay.UpdateProgress(mode == WorkshopUploadMode.MetadataOnly
                    ? T("Submitting metadata to Steam Workshop...")
                    : T("Submitting content and metadata to Steam Workshop..."),
                FormatUploadTaskDetail(plan), 58);
            var uploadProgress = new Progress<WorkshopUploadProgress>(UpdateSteamUploadProgress);
            _activeUploadMode = mode;
            var result = await SteamWorkshopUploader.UploadAsync(plan, uploadProgress);
            SetActivity(result.Message, WorkshopStatusTone.Positive);
            _taskOverlay.UpdateProgress(T("Upload complete."), T("Refreshing local upload records and change state."),
                100);
            var itemId = plan.Metadata.WorkshopItemId ?? plan.State.WorkshopItemId ?? ResolveCurrentWorkshopItemId();
            _taskOverlay.End();
            Main.Logger.Info(
                $"[Audit] Upload completed. ModId={plan.Mod.Id}, ItemId={itemId?.ToString() ?? "<unknown>"}, ContentSubmitted={result.ContentSubmitted}, Result={result.Message}.");

            var toastBody = result.ContentSubmitted
                ? T("Upload completed. MegaCrit will check the new build before players can download it.")
                : T("Upload completed.");
            ShowInfoToast(toastBody, T("Upload complete"), itemId);

            if (_autoOpenWorkshopAfterUpload)
                OpenWorkshopPage(itemId);
            if (result.RequiresGameVersionConfirmation)
                ShowRequiredGameVersionConfirmationPopup(itemId);
            if (_selected != null && string.Equals(_selected.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
            {
                _reviewCache.Remove(selectedPath);
                RebuildEditor(_selected);
            }
        }
        catch (WorkshopLegalAgreementException ex)
        {
            if (_selected != null && string.Equals(_selected.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                RebuildEditor(_selected);
            Fail(T("Upload blocked"), ex);
            var opened = TryShowWorkshopLegalAgreement();
            _taskOverlay.ShowError(T("Upload blocked"), T("Operation failed."), ex.Message);
            ShowErrorToast(FormatWorkshopLegalAgreementOpenResult(opened, true), T("Upload blocked"));
        }
        catch (Exception ex)
        {
            if (_selected != null && string.Equals(_selected.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                RebuildEditor(_selected);
            Fail(T("Upload failed"), ex);
            _taskOverlay.ShowError(T("Upload failed"), T("Operation failed."), ex.Message);
            ShowErrorToast(T("Upload failed. See log for details."), T("Upload failed"));
        }
        finally
        {
            SetBusy(false);
            _activeUploadMode = null;
            UpdateUploadPermissionControls();
        }
    }

    private void BindWorkshopItem(ulong id, WorkshopItemSummary? remote)
    {
        if (_selected == null || _workshopId == null)
            return;

        _workshopId.Text = id.ToString();
        SaveMetadata();
        _reviewCache.Remove(_selected.Path);
        UpdateWorkshopPageButtons();
        RebuildModList();
        _ = RefreshUploadPermissionAsync(forceRefresh: true);
        _ = RefreshReviewStatusAsync(false);
        _ = RefreshRemoteBaselineAsync(_selected, id, true);
        SetActivity(remote == null
            ? string.Format(T("Bound Workshop item {0}."), id)
            : string.Format(T("Bound Workshop item {0} ({1})."), remote.Title, id), WorkshopStatusTone.Positive);
    }

    private async Task EnsureRemoteBaselineAsync(LocalModInfo mod)
    {
        var metadata = WorkshopMetadataEditor.LoadOrCreate(mod);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(mod.Path)) ??
                    new WorkshopUploadState();
        var itemId = metadata.WorkshopItemId ?? state.WorkshopItemId;
        if (itemId is null or 0 || !NeedsRemoteBaseline(state, itemId.Value))
            return;

        await RefreshRemoteBaselineAsync(mod, itemId.Value, false);
    }

    private static bool NeedsRemoteBaseline(WorkshopUploadState state, ulong itemId)
    {
        return state.WorkshopItemId != itemId || state.Fingerprints.Count == 0;
    }

    private async Task RefreshRemoteBaselineAsync(
        LocalModInfo mod,
        ulong itemId,
        bool force,
        bool useLocalAdditionalPreviewBaseline = false,
        Action<string, string, double>? reportProgress = null,
        WorkshopItemSummary? prefetchedItem = null,
        IReadOnlyList<ulong>? prefetchedDependencies = null,
        IReadOnlyList<WorkshopAdditionalPreview>? prefetchedAdditionalPreviews = null,
        IReadOnlyDictionary<string, WorkshopItemSummary>? prefetchedLocalized = null)
    {
        try
        {
            var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(mod.Path)) ??
                        new WorkshopUploadState();
            if (!force && !NeedsRemoteBaseline(state, itemId))
                return;

            SetActivity(T("Refreshing remote baseline..."));
            var item = prefetchedItem;
            if (item == null)
            {
                reportProgress?.Invoke(
                    T("Refreshing remote baseline..."),
                    string.Format(T("Querying Workshop item {0} for comparison data."), itemId),
                    82);
                Main.Logger.Info(
                    $"[Audit] Remote baseline refresh started. ModId={mod.Id}, ItemId={itemId}, Force={force}.");
                item = (await SteamWorkshopLookup.GetItemsAsync([itemId], "english")).FirstOrDefault();
                if (item == null)
                {
                    reportProgress?.Invoke(
                        T("Refreshing remote baseline..."),
                        T("Default language data was not found. Requesting fallback Workshop data."),
                        84);
                    item = (await SteamWorkshopLookup.GetItemsAsync([itemId])).FirstOrDefault();
                }
            }
            else
            {
                Main.Logger.Info(
                    $"[Audit] Remote baseline refresh reusing prefetched data. ModId={mod.Id}, ItemId={itemId}, Force={force}.");
            }

            if (item == null)
            {
                SetActivity(string.Format(T("Workshop item {0} was not found."), itemId), WorkshopStatusTone.Warning);
                return;
            }

            IReadOnlyList<ulong> dependencies;
            if (prefetchedDependencies != null)
            {
                dependencies = prefetchedDependencies;
            }
            else
            {
                reportProgress?.Invoke(
                    T("Refreshing remote baseline..."),
                    T("Fetching dependencies for change detection."),
                    86);
                dependencies = await SteamWorkshopLookup.GetDependenciesAsync(itemId);
            }

            IReadOnlyList<WorkshopAdditionalPreview> additionalPreviews;
            if (prefetchedAdditionalPreviews != null)
            {
                additionalPreviews = prefetchedAdditionalPreviews;
            }
            else
            {
                reportProgress?.Invoke(
                    T("Refreshing remote baseline..."),
                    T("Fetching additional preview metadata for change detection."),
                    88);
                additionalPreviews = await SteamWorkshopLookup.GetAdditionalPreviewsAsync(itemId);
            }

            IReadOnlyDictionary<string, WorkshopItemSummary> localized;
            if (prefetchedLocalized != null)
            {
                localized = prefetchedLocalized;
            }
            else
            {
                reportProgress?.Invoke(
                    T("Refreshing remote baseline..."),
                    T("Fetching localized Workshop text for change detection."),
                    90);
                localized = await SteamWorkshopLookup.GetLocalizedItemAsync(
                    itemId,
                    WorkshopTagCatalog.LanguageOptions.Select(language => language.Code));
            }
            reportProgress?.Invoke(
                T("Refreshing remote baseline..."),
                string.Format(T("Calculating fingerprints for {0} localized entries and {1} additional preview(s)."),
                    localized.Count,
                    additionalPreviews.Count(preview => preview.PreviewType == EItemPreviewType.k_EItemPreviewType_Image)),
                92);
            var localMetadata = WorkshopTemplateService.LoadEffectiveMetadata(mod);
            if (state.WorkshopItemId != itemId)
                state.UploadedContentKey = null;
            state.WorkshopItemId = itemId;
            state.Fingerprints = BuildRemoteBaselineFingerprints(
                mod,
                item,
                dependencies,
                additionalPreviews,
                localized,
                localMetadata,
                useLocalAdditionalPreviewBaseline);
            var installedPath = SteamWorkshopLookup.TryGetInstalledContentPath(itemId);
            if (!string.IsNullOrWhiteSpace(installedPath))
            {
                reportProgress?.Invoke(
                    T("Refreshing remote baseline..."),
                    T("Reading installed Workshop content files for comparison."),
                    94);
                state.ContentFiles = StagingBuilder.EnumerateDirectoryFiles(installedPath)
                    .ToDictionary(
                        file => file.Path,
                        file => new ContentPackageFileState
                        {
                            Hash = file.Hash,
                            Size = file.Size,
                            LastWriteUtc = file.LastWriteUtc
                        },
                        StringComparer.OrdinalIgnoreCase);
            }

            reportProgress?.Invoke(
                T("Refreshing remote baseline..."),
                T("Writing remote comparison baseline."),
                96);

            WorkshopJson.Write(WorkshopPaths.StateFile(mod.Path), state);
            Main.Logger.Info(
                $"[Audit] Remote baseline refresh completed. ModId={mod.Id}, ItemId={itemId}, Fingerprints={FormatKeys(state.Fingerprints.Keys)}, ContentFiles={state.ContentFiles.Count}.");
            if (_selected != null && string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
            {
                RefreshChangeState();
                SetActivity(T("Remote baseline refreshed."));
            }
        }
        catch (Exception ex)
        {
            Fail(T("Remote baseline refresh failed"), ex);
            if (_selected != null && string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
                SetActivity(string.Format(T("Remote baseline refresh failed: {0}"), ex.Message),
                    WorkshopStatusTone.Danger);
        }
    }

    private static Dictionary<string, string> BuildRemoteBaselineFingerprints(
        LocalModInfo mod,
        WorkshopItemSummary item,
        IReadOnlyList<ulong> dependencies,
        IReadOnlyList<WorkshopAdditionalPreview> additionalPreviews,
        IReadOnlyDictionary<string, WorkshopItemSummary> localized,
        WorkshopMetadata localMetadata,
        bool useLocalAdditionalPreviewBaseline)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = WorkshopFingerprint.Text(item.Title),
            ["description"] = WorkshopFingerprint.Text(
                WorkshopRemoteText.NormalizeDescriptionForFingerprint(item.Description,
                    localMetadata.MarkdownConversion)),
            ["visibility"] = WorkshopFingerprint.Text(item.Visibility),
            ["tags"] = WorkshopFingerprint.Text(string.Join('\n', item.Tags.Order(StringComparer.OrdinalIgnoreCase))),
            ["dependencies"] = WorkshopFingerprint.Text(string.Join('\n', dependencies.Order())),
            ["gameVersions"] = WorkshopFingerprint.Text($"{localMetadata.MinBranch}\n{localMetadata.MaxBranch}"),
            ["preview"] = WorkshopFingerprint.File(WorkshopPaths.PreviewFile(mod.Path)),
            ["additionalPreviews"] = BuildRemoteAdditionalPreviewBaselineFingerprint(
                mod,
                localMetadata,
                additionalPreviews,
                useLocalAdditionalPreviewBaseline)
        };

        var installedPath = SteamWorkshopLookup.TryGetInstalledContentPath(item.Id);
        if (!string.IsNullOrWhiteSpace(installedPath))
            result["content"] =
                WorkshopFingerprint.ContentManifest(StagingBuilder.EnumerateDirectoryFiles(installedPath));

        foreach (var (language, localizedItem) in localized)
        {
            if (string.Equals(language, "english", StringComparison.OrdinalIgnoreCase))
                continue;

            var hasDistinctText =
                !string.Equals(localizedItem.Title, item.Title, StringComparison.Ordinal) ||
                !string.Equals(localizedItem.Description, item.Description, StringComparison.Ordinal);
            if (!hasDistinctText)
                continue;

            result[$"localized:{language}:title"] = WorkshopFingerprint.Text(localizedItem.Title);
            result[$"localized:{language}:description"] = WorkshopFingerprint.Text(
                WorkshopRemoteText.NormalizeDescriptionForFingerprint(localizedItem.Description,
                    localMetadata.MarkdownConversion));
        }

        return result;
    }

    private static string BuildRemoteAdditionalPreviewBaselineFingerprint(
        LocalModInfo mod,
        WorkshopMetadata localMetadata,
        IReadOnlyList<WorkshopAdditionalPreview> additionalPreviews,
        bool useLocalAdditionalPreviewBaseline)
    {
        if (useLocalAdditionalPreviewBaseline)
            return WorkshopUploadPlanner.BuildAdditionalPreviewFingerprint(mod, localMetadata);

        var remoteImages = additionalPreviews
            .Where(preview => preview.PreviewType == EItemPreviewType.k_EItemPreviewType_Image)
            .OrderBy(preview => preview.Index)
            .Select(preview => $"{preview.Index}:{preview.OriginalFileName}:{preview.Url}")
            .ToArray();
        return remoteImages.Length == 0
            ? WorkshopUploadPlanner.BuildAdditionalPreviewFingerprint(mod, localMetadata)
            : WorkshopFingerprint.Text(string.Join('\n', remoteImages));
    }

    private async Task SyncBoundWorkshopAsync()
    {
        if (_selected == null)
            return;

        var selectedPath = _selected.Path;
        try
        {
            _taskOverlay.Begin(T("Syncing remote info"));
            _taskOverlay.UpdateProgress(T("Saving metadata..."), T("Writing the current binding before querying Steam."),
                8);
            SaveMetadata();
            var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
            if (metadata.WorkshopItemId == null)
            {
                SetActivity(T("No Workshop item id is bound."), WorkshopStatusTone.Warning);
                _taskOverlay.ShowError(T("Remote sync failed"), T("Operation failed."), T("No Workshop item id is bound."));
                ShowErrorToast(T("No Workshop item id is bound."), T("Remote sync failed"));
                return;
            }

            _taskOverlay.UpdateProgress(T("Fetching Workshop item..."),
                string.Format(T("Requesting default language data for Workshop item {0}."),
                    metadata.WorkshopItemId.Value),
                28);
            var defaultItem = (await SteamWorkshopLookup.GetItemsAsync([metadata.WorkshopItemId.Value], "english"))
                              .FirstOrDefault() ??
                              (await SteamWorkshopLookup.GetItemsAsync([metadata.WorkshopItemId.Value]))
                              .FirstOrDefault();
            if (defaultItem == null)
            {
                var notFoundMessage = string.Format(T("Workshop item {0} was not found."),
                    metadata.WorkshopItemId.Value);
                SetActivity(notFoundMessage, WorkshopStatusTone.Warning);
                _taskOverlay.ShowError(T("Remote sync failed"), T("Operation failed."), notFoundMessage);
                ShowErrorToast(notFoundMessage, T("Remote sync failed"));
                return;
            }

            Main.Logger.Info(
                $"[Audit] Remote sync started. ModId={_selected.Id}, ItemId={metadata.WorkshopItemId.Value}.");
            _permissionCache.Remove(metadata.WorkshopItemId.Value);
            var remoteSnapshot = await ApplyRemoteInfoAsync(defaultItem, _taskOverlay.UpdateProgress);
            var (syncedLanguages, remoteLocalized) = await SyncRemoteLocalizedInfoAsync(
                metadata.WorkshopItemId.Value,
                defaultItem,
                _taskOverlay.UpdateProgress);
            await RefreshRemoteBaselineAsync(
                _selected,
                metadata.WorkshopItemId.Value,
                true,
                useLocalAdditionalPreviewBaseline: true,
                reportProgress: _taskOverlay.UpdateProgress,
                prefetchedItem: defaultItem,
                prefetchedDependencies: remoteSnapshot.Dependencies,
                prefetchedAdditionalPreviews: remoteSnapshot.AdditionalPreviews,
                prefetchedLocalized: remoteLocalized);
            var message = string.Format(T("Synced remote info from {0} ({1})."), defaultItem.Title,
                defaultItem.Id) + (syncedLanguages.Count == 0 ? "" : $" {string.Join(", ", syncedLanguages)}");
            SetActivity(message, WorkshopStatusTone.Positive);
            _taskOverlay.UpdateProgress(T("Remote sync complete."), T("Refreshing the editor with the synced values."),
                100);
            _taskOverlay.End();
            Main.Logger.Info(
                $"[Audit] Remote sync completed. ModId={_selected.Id}, ItemId={defaultItem.Id}, SyncedLanguages={FormatKeys(syncedLanguages)}.");
            ShowInfoToast(T("Remote information synced."), T("Remote sync complete"), defaultItem.Id);
            if (_selected != null && string.Equals(_selected.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                RebuildEditor(_selected);
        }
        catch (Exception ex)
        {
            Fail(T("Remote sync failed"), ex);
            _taskOverlay.ShowError(T("Remote sync failed"), T("Operation failed."), ex.Message);
            ShowErrorToast(T("Remote sync failed. See log for details."), T("Remote sync failed"));
        }
    }

    private sealed record SyncedRemoteSnapshot(
        List<ulong> Dependencies,
        List<WorkshopAdditionalPreview> AdditionalPreviews);

    private async Task<SyncedRemoteSnapshot> ApplyRemoteInfoAsync(
        WorkshopItemSummary item,
        Action<string, string, double>? reportProgress = null)
    {
        if (_selected == null)
            return new SyncedRemoteSnapshot([], []);

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                    new WorkshopUploadState();
        reportProgress?.Invoke(T("Applying remote info..."), T("Writing title and description files."), 40);
        if (_title != null && IsInstanceValid(_title))
            _title.Text = item.Title;
        await File.WriteAllTextAsync(WorkshopPaths.TitleFile(_selected.Path), item.Title);
        reportProgress?.Invoke(T("Applying remote info..."), T("Converting remote description to Markdown."), 43);
        var markdownDescription = SteamBbCodeToMarkdown.Convert(item.Description, metadata.MarkdownConversion);
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            if (_description != null && IsInstanceValid(_description))
                _description.Text = markdownDescription;
            await File.WriteAllTextAsync(WorkshopPaths.DescriptionMarkdownFile(_selected.Path), markdownDescription);
        }

        reportProgress?.Invoke(T("Applying remote info..."), T("Updating visibility and tag selections."), 47);
        metadata.Title = item.Title;
        metadata.Description = MarkdownToSteamBbCode.Convert(markdownDescription, metadata.MarkdownConversion);
        if (!string.IsNullOrWhiteSpace(item.Visibility))
        {
            metadata.Visibility = item.Visibility;
            _visibilityValue = item.Visibility;
            _visibility?.SetValue(item.Visibility);
        }

        if (item.Tags.Count > 0)
        {
            metadata.Tags = item.Tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _tagSelection.Clear();
            foreach (var tag in metadata.Tags)
                _tagSelection.Add(tag);
        }

        if (!string.IsNullOrWhiteSpace(item.PreviewUrl))
        {
            reportProgress?.Invoke(T("Applying remote info..."), T("Downloading preview image."), 52);
            await DownloadPreviewAsync(item.PreviewUrl, state, reportProgress, 52, 58);
        }

        reportProgress?.Invoke(T("Applying remote info..."), T("Requesting additional preview image list."), 60);
        var remoteAdditionalPreviews = await SteamWorkshopLookup.GetAdditionalPreviewsAsync(item.Id);
        metadata.AdditionalPreviewImages = await DownloadAdditionalPreviewsAsync(
            remoteAdditionalPreviews,
            state,
            reportProgress,
            60,
            68);

        reportProgress?.Invoke(T("Applying remote info..."), T("Fetching Workshop dependencies."), 70);
        var dependencies = await SteamWorkshopLookup.GetDependenciesAsync(item.Id);
        metadata.Dependencies = dependencies.Distinct().Order().ToList();
        var missingDeps = metadata.Dependencies.Where(id => !_dependencyTitles.ContainsKey(id)).ToArray();
        if (missingDeps.Length > 0)
        {
            reportProgress?.Invoke(
                T("Applying remote info..."),
                string.Format(T("Fetching titles for {0} dependency item(s)."), missingDeps.Length),
                74);
            foreach (var dependency in await SteamWorkshopLookup.GetItemsAsync(missingDeps))
                _dependencyTitles[dependency.Id] = dependency;
        }

        reportProgress?.Invoke(T("Applying remote info..."), T("Writing synced metadata."), 78);
        RebuildInlineDependencyList(metadata);
        WorkshopJson.Write(WorkshopPaths.StateFile(_selected.Path), state);
        WorkshopJson.Write(WorkshopPaths.MetadataFile(_selected.Path), metadata);
        return new SyncedRemoteSnapshot(dependencies, remoteAdditionalPreviews);
    }

    private async Task ApplyRemoteInfoSafelyAsync(WorkshopItemSummary item)
    {
        try
        {
            _taskOverlay.Begin(T("Syncing remote info"));
            _taskOverlay.UpdateProgress(T("Fetching Workshop item..."),
                string.Format(T("Requesting default language data for Workshop item {0}."), item.Id), 28);
            var fullItem = (await SteamWorkshopLookup.GetItemsAsync([item.Id], "english")).FirstOrDefault() ?? item;
            var remoteSnapshot = await ApplyRemoteInfoAsync(fullItem, _taskOverlay.UpdateProgress);
            var (_, remoteLocalized) = await SyncRemoteLocalizedInfoAsync(
                fullItem.Id,
                fullItem,
                _taskOverlay.UpdateProgress);
            if (_selected != null)
                await RefreshRemoteBaselineAsync(
                    _selected,
                    fullItem.Id,
                    true,
                    useLocalAdditionalPreviewBaseline: true,
                    reportProgress: _taskOverlay.UpdateProgress,
                    prefetchedItem: fullItem,
                    prefetchedDependencies: remoteSnapshot.Dependencies,
                    prefetchedAdditionalPreviews: remoteSnapshot.AdditionalPreviews,
                    prefetchedLocalized: remoteLocalized);
            var message = string.Format(T("Synced remote info from {0} ({1})."), fullItem.Title, fullItem.Id);
            SetActivity(message, WorkshopStatusTone.Positive);
            _taskOverlay.UpdateProgress(T("Remote sync complete."), T("Refreshing the editor with the synced values."),
                100);
            _taskOverlay.End();
            Main.Logger.Info(
                $"[Audit] Remote sync completed from bind flow. ItemId={fullItem.Id}, Title={fullItem.Title}.");
            ShowInfoToast(T("Remote information synced."), T("Remote sync complete"), fullItem.Id);
            if (_selected != null)
                RebuildEditor(_selected);
        }
        catch (Exception ex)
        {
            Fail(T("Remote sync failed"), ex);
            _taskOverlay.ShowError(T("Remote sync failed"), T("Operation failed."), ex.Message);
            ShowErrorToast(T("Remote sync failed. See log for details."), T("Remote sync failed"));
        }
    }

    private async Task<(List<string> SyncedLanguages, Dictionary<string, WorkshopItemSummary> RemoteLocalized)>
        SyncRemoteLocalizedInfoAsync(
        ulong itemId,
        WorkshopItemSummary defaultItem,
        Action<string, string, double>? reportProgress = null)
    {
        if (_selected == null)
            return ([], new Dictionary<string, WorkshopItemSummary>(StringComparer.OrdinalIgnoreCase));

        var languages = WorkshopTagCatalog.LanguageOptions
            .Select(language => language.Code)
            .Append(_metadataLanguage)
            .Where(language => !string.Equals(language, "english", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        reportProgress?.Invoke(
            T("Syncing remote info"),
            string.Format(T("Checking localized text for {0} language(s)."), languages.Length),
            76);
        var remote = await SteamWorkshopLookup.GetLocalizedItemAsync(itemId, languages);
        var synced = new List<string>();
        var index = 0;
        foreach (var (language, item) in remote)
        {
            index++;
            reportProgress?.Invoke(
                T("Syncing remote info"),
                string.Format(T("Processing localized text {0}/{1}: {2}."), index, remote.Count,
                    FormatLanguage(language)),
                76 + Math.Min(6, index * 6d / Math.Max(1, remote.Count)));
            var isCurrent = string.Equals(language, _metadataLanguage, StringComparison.OrdinalIgnoreCase);
            var hasDistinctRemoteText =
                !string.Equals(item.Title, defaultItem.Title, StringComparison.Ordinal) ||
                !string.Equals(item.Description, defaultItem.Description, StringComparison.Ordinal);
            var localExists =
                Directory.Exists(Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), language));
            if (!isCurrent && !localExists && !hasDistinctRemoteText)
                continue;

            WriteRemoteLanguage(language, item);
            synced.Add(language);
        }

        _metadataLanguageSelect?.SetOptions(GetMetadataLanguageChoices(_selected).ToArray(), _metadataLanguage);
        if (!string.Equals(_metadataLanguage, "english", StringComparison.OrdinalIgnoreCase) &&
            synced.Contains(_metadataLanguage, StringComparer.OrdinalIgnoreCase))
            LoadLanguageText();
        return (synced, remote);
    }

    private void WriteRemoteLanguage(string language, WorkshopItemSummary item)
    {
        if (_selected == null)
            return;

        var dir = Path.Combine(WorkshopPaths.LocalizedDirectory(_selected.Path), language);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, WorkshopPaths.TitleFileName), item.Title);
        File.WriteAllText(
            Path.Combine(dir, WorkshopPaths.DescriptionMarkdownFileName),
            SteamBbCodeToMarkdown.Convert(
                item.Description,
                WorkshopMetadataEditor.LoadOrCreate(_selected).MarkdownConversion));
    }

    private async Task DownloadPreviewAsync(
        string url,
        WorkshopUploadState state,
        Action<string, string, double>? reportProgress,
        double startProgress,
        double endProgress)
    {
        if (_selected == null)
            return;

        var existingPreviewPath = WorkshopPaths.PreviewFile(_selected.Path);
        if (!string.IsNullOrWhiteSpace(state.SyncedPreviewUrl) &&
            string.Equals(state.SyncedPreviewUrl, url, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(state.SyncedPreviewHash) &&
            File.Exists(existingPreviewPath) &&
            string.Equals(WorkshopFingerprint.File(existingPreviewPath), state.SyncedPreviewHash,
                StringComparison.OrdinalIgnoreCase))
        {
            Main.Logger.Info(
                $"[Audit] Reused cached main preview image. ModId={_selected.Id}, File={Path.GetFileName(existingPreviewPath)}.");
            reportProgress?.Invoke(
                T("Applying remote info..."),
                string.Format(T("Saved main preview image: {0}."), Path.GetFileName(existingPreviewPath)),
                endProgress);
            RefreshPreviewTexture(existingPreviewPath);
            return;
        }

        using var response = await GetPreviewResponseWithRetryAsync(
            url,
            T("main preview image"),
            reportProgress,
            startProgress);
        reportProgress?.Invoke(
            T("Applying remote info..."),
            T("Saving main preview image."),
            startProgress + (endProgress - startProgress) * 0.65d);
        var result = await WorkshopPreviewImageProcessor.SaveRemoteContentPreservingFormatAsync(
            response.Content,
            ext => WorkshopPaths.PreviewFileForExtension(_selected.Path, ext));
        WorkshopPaths.DeleteOtherPreviewFiles(_selected.Path, result.SavedPath);

        state.SyncedPreviewUrl = url;
        state.SyncedPreviewFileName = Path.GetFileName(result.SavedPath);
        state.SyncedPreviewHash = WorkshopFingerprint.File(result.SavedPath);

        reportProgress?.Invoke(
            T("Applying remote info..."),
            string.Format(T("Saved main preview image: {0}."), Path.GetFileName(result.SavedPath)),
            endProgress);
        RefreshPreviewTexture(result.SavedPath);
    }

    private async Task<List<string>> DownloadAdditionalPreviewsAsync(
        IReadOnlyList<WorkshopAdditionalPreview> previews,
        WorkshopUploadState state,
        Action<string, string, double>? reportProgress,
        double startProgress,
        double endProgress)
    {
        if (_selected == null)
            return [];

        var imagePreviews = previews
            .Where(preview => preview.PreviewType == EItemPreviewType.k_EItemPreviewType_Image &&
                              !string.IsNullOrWhiteSpace(preview.Url))
            .OrderBy(preview => preview.Index)
            .ToArray();
        var dir = WorkshopPaths.AdditionalPreviewsDirectory(_selected.Path);
        Directory.CreateDirectory(dir);

        if (imagePreviews.Length == 0)
        {
            foreach (var file in Directory.EnumerateFiles(dir))
                File.Delete(file);
            state.SyncedAdditionalPreviews.Clear();
            reportProgress?.Invoke(
                T("Applying remote info..."),
                T("No remote additional preview images were found."),
                endProgress);
            return [];
        }

        var reusableByUrl = new Dictionary<string, Queue<SyncedRemotePreviewState>>(StringComparer.Ordinal);
        foreach (var entry in state.SyncedAdditionalPreviews)
        {
            if (string.IsNullOrWhiteSpace(entry.Url) ||
                string.IsNullOrWhiteSpace(entry.FileName) ||
                string.IsNullOrWhiteSpace(entry.Hash))
                continue;

            var candidatePath = Path.Combine(dir, entry.FileName);
            if (!File.Exists(candidatePath) ||
                !string.Equals(WorkshopFingerprint.File(candidatePath), entry.Hash, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!reusableByUrl.TryGetValue(entry.Url, out var queue))
            {
                queue = new Queue<SyncedRemotePreviewState>();
                reusableByUrl[entry.Url] = queue;
            }

            queue.Enqueue(entry);
        }

        var result = new List<string>();
        var keptFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nextSyncedStates = new List<SyncedRemotePreviewState>();
        for (var index = 0; index < imagePreviews.Length; index++)
        {
            var preview = imagePreviews[index];
            var itemStartProgress = startProgress + (endProgress - startProgress) * index / imagePreviews.Length;
            var itemEndProgress = startProgress + (endProgress - startProgress) * (index + 1) / imagePreviews.Length;

            if (reusableByUrl.TryGetValue(preview.Url, out var queue) && queue.Count > 0)
            {
                var reused = queue.Dequeue();
                result.Add(reused.FileName);
                keptFileNames.Add(reused.FileName);
                nextSyncedStates.Add(reused);
                Main.Logger.Info(
                    $"[Audit] Reused cached additional preview image. ModId={_selected.Id}, Index={index + 1}, File={reused.FileName}.");
                reportProgress?.Invoke(
                    T("Applying remote info..."),
                    string.Format(T("Saved additional preview image {0} of {1}: {2}."), index + 1,
                        imagePreviews.Length,
                        reused.FileName),
                    itemEndProgress);
                continue;
            }

            using var response = await GetPreviewResponseWithRetryAsync(
                preview.Url,
                string.Format(T("additional preview image {0} of {1}"), index + 1, imagePreviews.Length),
                reportProgress,
                itemStartProgress);
            var preferredName = string.IsNullOrWhiteSpace(preview.OriginalFileName)
                ? $"preview-{preview.Index + 1}"
                : preview.OriginalFileName;
            reportProgress?.Invoke(
                T("Applying remote info..."),
                string.Format(T("Saving additional preview image {0} of {1}."), index + 1,
                    imagePreviews.Length),
                itemStartProgress + (itemEndProgress - itemStartProgress) * 0.65d);
            var saved = await WorkshopPreviewImageProcessor.SaveRemoteContentPreservingFormatAsync(
                response.Content,
                ext => Path.Combine(dir, CreateUniqueAdditionalPreviewFileName(dir, preferredName, ext)));
            var fileName = Path.GetFileName(saved.SavedPath);
            result.Add(fileName);
            keptFileNames.Add(fileName);
            nextSyncedStates.Add(new SyncedRemotePreviewState
            {
                Url = preview.Url,
                FileName = fileName,
                Hash = WorkshopFingerprint.File(saved.SavedPath)
            });
            reportProgress?.Invoke(
                T("Applying remote info..."),
                string.Format(T("Saved additional preview image {0} of {1}: {2}."), index + 1,
                    imagePreviews.Length,
                    fileName),
                itemEndProgress);
        }

        foreach (var file in Directory.EnumerateFiles(dir))
            if (!keptFileNames.Contains(Path.GetFileName(file)))
                File.Delete(file);

        state.SyncedAdditionalPreviews = nextSyncedStates;
        return result;
    }

    private static async Task<HttpResponseMessage> GetPreviewResponseWithRetryAsync(
        string url,
        string label,
        Action<string, string, double>? reportProgress,
        double progress)
    {
        for (var attempt = 1; attempt <= PreviewDownloadMaxAttempts; attempt++)
        {
            try
            {
                reportProgress?.Invoke(
                    T("Applying remote info..."),
                    string.Format(T("Downloading {0} (attempt {1}/{2})."), label, attempt,
                        PreviewDownloadMaxAttempts),
                    progress);
                var response = await PreviewHttpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (IsRetryableStatusCode(response) && attempt < PreviewDownloadMaxAttempts)
                {
                    Main.Logger.Warn(
                        $"[Audit] Preview image download returned retryable status. Label={label}, Attempt={attempt}, Status={(int)response.StatusCode} {response.StatusCode}.");
                    response.Dispose();
                    await Task.Delay(TimeSpan.FromMilliseconds(600 * attempt));
                    continue;
                }

                response.EnsureSuccessStatusCode();
                return response;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException &&
                                       attempt < PreviewDownloadMaxAttempts)
            {
                Main.Logger.Warn(
                    $"[Audit] Preview image download failed; retrying. Label={label}, Attempt={attempt}, Error={ex.Message}");
                await Task.Delay(TimeSpan.FromMilliseconds(600 * attempt));
            }
        }

        throw new InvalidOperationException($"Failed to download {label} after {PreviewDownloadMaxAttempts} attempts.");
    }

    private static bool IsRetryableStatusCode(HttpResponseMessage response)
    {
        var code = (int)response.StatusCode;
        return code == 408 || code == 429 || code >= 500;
    }

    private WorkshopPreviewTextureRect CreatePreviewImage(LocalModInfo mod)
    {
        EnsurePreviewPlaceholder(mod);
        var preview = new WorkshopPreviewTextureRect
        {
            CustomMinimumSize = new Vector2(280f, 158f),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };
        var previewPath = WorkshopPaths.PreviewFile(mod.Path);
        if (File.Exists(previewPath))
            preview.LoadFromFile(previewPath);
        else
            preview.ClearPreview();
        return preview;
    }

    private static void EnsurePreviewPlaceholder(LocalModInfo mod)
    {
        var existing = WorkshopPaths.PreviewFile(mod.Path);
        if (File.Exists(existing))
            return;

        var target = WorkshopPaths.DefaultPlaceholderPreviewFile(mod.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var source = typeof(WorkshopUploaderSubmenu).Assembly
            .GetManifestResourceStream(WorkshopPaths.PlaceholderPreviewResourceName);
        if (source == null)
            return;

        using var destination = File.Create(target);
        source.CopyTo(destination);
    }

    private void RefreshPreviewTexture(string path)
    {
        if (_previewImage != null && IsInstanceValid(_previewImage))
        {
            if (File.Exists(path))
                _previewImage.LoadFromFile(path);
            else
                _previewImage.ClearPreview();
        }

        RefreshPreviewMetadataUi(path);
    }

    private void ImportPreview()
    {
        if (_selected == null)
            return;

        var selected = _selected;
        RitsuFileDialog.Show(
            this,
            new RitsuFileDialogOptions
            {
                Title = T("Import Preview"),
                Mode = FileDialog.FileModeEnum.OpenFile,
                StateKey = $"{Const.ModId}.preview",
                Filters =
                [
                    "*.png,*.jpg,*.jpeg,*.gif,*.webp;Image files",
                    "*.png;PNG",
                    "*.jpg,*.jpeg;JPEG",
                    "*.gif;GIF",
                    "*.webp;WEBP"
                ]
            },
            paths =>
            {
                if (paths.Count == 0 || _selected == null ||
                    !string.Equals(_selected.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                    return;

                try
                {
                    var result = WorkshopPreviewImageProcessor.ImportFilePreservingOriginal(
                        paths[0],
                        ext => WorkshopPaths.PreviewFileForExtension(_selected.Path, ext));
                    WorkshopPaths.DeleteOtherPreviewFiles(_selected.Path, result.SavedPath);
                    RefreshPreviewTexture(result.SavedPath);
                    SaveDraftAndRefreshChangedSlots("preview");

                    if (result.Info.ExceedsSteamLimit)
                    {
                        if (result.Info.Format == WorkshopPreviewImageFormat.Gif)
                        {
                            var warning = string.Format(
                                T("GIF saved, but its size ({0}) exceeds Steam Workshop's 1 MB limit. Compress the GIF under 1 MB externally before uploading, or click Optimize (JPG) to convert frame 1 to a static JPG."),
                                FormatBytes(result.Info.FileSizeBytes));
                            SetActivity(warning, WorkshopStatusTone.Warning);
                            ShowWarningToast(warning, T("Preview exceeds 1 MB limit"));
                        }
                        else
                        {
                            SetActivity(
                                string.Format(T("Saved main preview image: {0}."), Path.GetFileName(result.SavedPath)),
                                WorkshopStatusTone.Warning);
                            RitsuModalHost.ShowConfirm(
                                this,
                                T("Preview exceeds 1 MB limit"),
                                string.Format(
                                    T("This image is {0}, which exceeds Steam Workshop's 1 MB upload limit. Do you want to optimize it to JPG under 1 MB now, or keep the original file for now?"),
                                    FormatBytes(result.Info.FileSizeBytes)),
                                OptimizeMainPreviewCore,
                                confirmText: T("Optimize (JPG)"),
                                cancelText: T("Keep Original"));
                        }
                    }
                    else if (result.ConvertedFromUnsupportedFormat)
                    {
                        SetActivity(
                            string.Format(T("Converted and saved main preview image: {0}."),
                                Path.GetFileName(result.SavedPath)),
                            WorkshopStatusTone.Positive);
                    }
                    else
                    {
                        SetActivity(
                            string.Format(T("Saved main preview image: {0}."), Path.GetFileName(result.SavedPath)),
                            WorkshopStatusTone.Positive);
                    }
                }
                catch (Exception ex)
                {
                    Fail(T("Import Preview"), ex);
                    ShowErrorToast(ex.Message, T("Import Preview"));
                }
            });
    }

    private void RequestOptimizeMainPreview()
    {
        if (_selected == null)
            return;

        var currentPath = WorkshopPaths.PreviewFile(_selected.Path);
        if (!File.Exists(currentPath))
        {
            SetActivity(T("No preview image to optimize."), WorkshopStatusTone.Warning);
            return;
        }

        var info = WorkshopPreviewImageProcessor.InspectFile(currentPath);
        if (info is { Format: WorkshopPreviewImageFormat.Gif })
        {
            RitsuModalHost.ShowConfirm(
                this,
                T("Convert GIF to static JPG?"),
                T("Optimizing a GIF converts its first frame into a static JPG image and removes animation. Continue?"),
                OptimizeMainPreviewCore,
                confirmText: T("Optimize (JPG)"),
                cancelText: T("Cancel"));
            return;
        }

        OptimizeMainPreviewCore();
    }

    private void OptimizeMainPreviewCore()
    {
        if (_selected == null)
            return;

        try
        {
            var currentPath = WorkshopPaths.PreviewFile(_selected.Path);
            if (!File.Exists(currentPath))
                return;

            var targetPath = WorkshopPaths.PreviewFileForExtension(_selected.Path, ".jpg");
            var optimizedInfo = WorkshopPreviewImageProcessor.OptimizeFileToJpg(currentPath, targetPath);
            WorkshopPaths.DeleteOtherPreviewFiles(_selected.Path, targetPath);
            RefreshPreviewTexture(targetPath);
            SaveDraftAndRefreshChangedSlots("preview");

            var message = string.Format(
                T("Optimized preview image to JPG ({0})."),
                FormatBytes(optimizedInfo.FileSizeBytes));
            SetActivity(message, WorkshopStatusTone.Positive);
            ShowInfoToast(message, T("Optimize (JPG)"));
        }
        catch (Exception ex)
        {
            Fail(T("Optimize (JPG)"), ex);
            ShowErrorToast(ex.Message, T("Optimize (JPG)"));
        }
    }

    private void ImportAdditionalPreview()
    {
        if (_selected == null)
            return;

        var selected = _selected;
        RitsuFileDialog.Show(
            this,
            new RitsuFileDialogOptions
            {
                Title = T("Import Additional Preview"),
                Mode = FileDialog.FileModeEnum.OpenFiles,
                StateKey = $"{Const.ModId}.additional_previews",
                Filters =
                [
                    "*.png,*.jpg,*.jpeg,*.gif,*.webp;Image files",
                    "*.png;PNG",
                    "*.jpg,*.jpeg;JPEG",
                    "*.gif;GIF",
                    "*.webp;WEBP"
                ]
            },
            paths =>
            {
                if (paths.Count == 0 || _selected == null ||
                    !string.Equals(_selected.Path, selected.Path, StringComparison.OrdinalIgnoreCase))
                    return;

                try
                {
                    var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
                    var dir = WorkshopPaths.AdditionalPreviewsDirectory(_selected.Path);
                    Directory.CreateDirectory(dir);
                    var overLimitCount = 0;
                    var overLimitGifCount = 0;
                    foreach (var source in paths)
                    {
                        var result = WorkshopPreviewImageProcessor.ImportFilePreservingOriginal(
                            source,
                            ext => Path.Combine(dir, CreateUniqueAdditionalPreviewFileName(dir, source, ext)));
                        var fileName = Path.GetFileName(result.SavedPath);
                        metadata.AdditionalPreviewImages.Add(fileName);
                        if (result.Info.ExceedsSteamLimit)
                        {
                            overLimitCount++;
                            if (result.Info.Format == WorkshopPreviewImageFormat.Gif)
                                overLimitGifCount++;
                        }
                    }

                    SaveAdditionalPreviewMetadata(metadata);
                    RebuildAdditionalPreviewRows(metadata);
                    if (overLimitCount > 0)
                    {
                        var warning = overLimitGifCount > 0
                            ? string.Format(
                                T("{0} imported image(s) exceed Steam Workshop's 1 MB limit. Click Optimize on static images, or compress GIFs externally before uploading."),
                                overLimitCount)
                            : string.Format(
                                T("{0} imported image(s) exceed Steam Workshop's 1 MB limit. Click Optimize on each row to compress to JPG before uploading."),
                                overLimitCount);
                        SetActivity(warning, WorkshopStatusTone.Warning);
                        ShowWarningToast(warning, T("Preview exceeds 1 MB limit"));
                    }
                    else
                    {
                        SetActivity(FormatAdditionalPreviews(metadata), WorkshopStatusTone.Positive);
                    }
                }
                catch (Exception ex)
                {
                    Fail(T("Import Additional Preview"), ex);
                    ShowErrorToast(ex.Message, T("Import Additional Preview"));
                }
            });
    }

    private void RequestOptimizeAdditionalPreview(string fileName)
    {
        if (_selected == null)
            return;

        var normalized = WorkshopPaths.NormalizeAdditionalPreviewFileName(fileName);
        var path = WorkshopPaths.AdditionalPreviewFile(_selected.Path, normalized);
        if (!File.Exists(path))
        {
            SetActivity(T("Preview file not found."), WorkshopStatusTone.Warning);
            return;
        }

        var info = WorkshopPreviewImageProcessor.InspectFile(path);
        if (info is { Format: WorkshopPreviewImageFormat.Gif })
        {
            RitsuModalHost.ShowConfirm(
                this,
                T("Convert GIF to static JPG?"),
                T("Optimizing a GIF converts its first frame into a static JPG image and removes animation. Continue?"),
                () => OptimizeAdditionalPreviewCore(normalized),
                confirmText: T("Optimize (JPG)"),
                cancelText: T("Cancel"));
            return;
        }

        OptimizeAdditionalPreviewCore(normalized);
    }

    private void OptimizeAdditionalPreviewCore(string fileName)
    {
        if (_selected == null)
            return;

        try
        {
            var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
            var dir = WorkshopPaths.AdditionalPreviewsDirectory(_selected.Path);
            var normalized = WorkshopPaths.NormalizeAdditionalPreviewFileName(fileName);
            var sourcePath = WorkshopPaths.AdditionalPreviewFile(_selected.Path, normalized);
            if (!File.Exists(sourcePath))
                return;

            var alreadyJpg = Path.GetExtension(normalized).Equals(".jpg", StringComparison.OrdinalIgnoreCase);
            var targetFileName = alreadyJpg
                ? normalized
                : CreateUniqueAdditionalPreviewFileName(dir, normalized, ".jpg");
            var targetPath = Path.Combine(dir, targetFileName);

            var optimizedInfo = WorkshopPreviewImageProcessor.OptimizeFileToJpg(sourcePath, targetPath);

            if (!string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                for (var i = 0; i < metadata.AdditionalPreviewImages.Count; i++)
                {
                    if (string.Equals(
                            WorkshopPaths.NormalizeAdditionalPreviewFileName(metadata.AdditionalPreviewImages[i]),
                            normalized,
                            StringComparison.OrdinalIgnoreCase))
                        metadata.AdditionalPreviewImages[i] = targetFileName;
                }

                if (File.Exists(sourcePath))
                    File.Delete(sourcePath);
            }

            SaveAdditionalPreviewMetadata(metadata);
            RebuildAdditionalPreviewRows(metadata);

            var message = string.Format(
                T("Optimized preview image to JPG ({0})."),
                FormatBytes(optimizedInfo.FileSizeBytes));
            SetActivity(message, WorkshopStatusTone.Positive);
            ShowInfoToast(message, T("Optimize"));
        }
        catch (Exception ex)
        {
            Fail(T("Optimize"), ex);
            ShowErrorToast(ex.Message, T("Optimize"));
        }
    }

    private void RemoveAdditionalPreview(string fileName)
    {
        if (_selected == null)
            return;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var normalized = WorkshopPaths.NormalizeAdditionalPreviewFileName(fileName);
        metadata.AdditionalPreviewImages.RemoveAll(item =>
            string.Equals(WorkshopPaths.NormalizeAdditionalPreviewFileName(item), normalized,
                StringComparison.OrdinalIgnoreCase));
        var path = WorkshopPaths.AdditionalPreviewFile(_selected.Path, normalized);
        if (File.Exists(path))
            File.Delete(path);
        SaveAdditionalPreviewMetadata(metadata);
        RebuildAdditionalPreviewRows(metadata);
    }

    private void MoveAdditionalPreview(string fileName, int delta)
    {
        if (_selected == null)
            return;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var previews = metadata.AdditionalPreviewImages
            .Select(WorkshopPaths.NormalizeAdditionalPreviewFileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var index = previews.FindIndex(item => string.Equals(item, fileName, StringComparison.OrdinalIgnoreCase));
        var target = index + delta;
        if (index < 0 || target < 0 || target >= previews.Count)
            return;

        (previews[index], previews[target]) = (previews[target], previews[index]);
        metadata.AdditionalPreviewImages = previews;
        SaveAdditionalPreviewMetadata(metadata);
        RebuildAdditionalPreviewRows(metadata);
    }

    private void SaveAdditionalPreviewMetadata(WorkshopMetadata metadata)
    {
        if (_selected == null)
            return;

        metadata.AdditionalPreviewImages = metadata.AdditionalPreviewImages
            .Select(WorkshopPaths.NormalizeAdditionalPreviewFileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        WorkshopJson.Write(WorkshopPaths.MetadataFile(_selected.Path), metadata);
        SaveDraftAndRefreshChangedSlots("additionalPreviews");
    }

    private static string CreateUniqueAdditionalPreviewFileName(string directory, string source, string extension)
    {
        var stem = WorkshopPaths.NormalizeAdditionalPreviewFileName(Path.GetFileNameWithoutExtension(source));
        if (string.IsNullOrWhiteSpace(stem))
            stem = "preview";

        var normalizedExt = string.IsNullOrWhiteSpace(extension)
            ? ".jpg"
            : extension.StartsWith('.')
                ? extension.ToLowerInvariant()
                : $".{extension.ToLowerInvariant()}";

        for (var index = 0;; index++)
        {
            var fileName = index == 0
                ? $"{stem}{normalizedExt}"
                : $"{stem}-{index + 1}{normalizedExt}";
            if (!File.Exists(Path.Combine(directory, fileName)))
                return fileName;
        }
    }

    private void EnsureTagsRefreshedInBackground()
    {
        if (_tagRefreshStarted)
            return;

        _tagRefreshStarted = true;
        _ = RefreshTagsFromWorkshopAsync();
    }

    private async Task RefreshTagsFromWorkshopAsync()
    {
        try
        {
            if (_tagSourceStatus != null && IsInstanceValid(_tagSourceStatus))
                _tagSourceStatus.Text = T("Refreshing Workshop tags...");
            _tagOptions = MergeTagOptions(await SteamWorkshopLookup.GetObservedTagsAsync());
            RebuildInlineTagGroups();
        }
        catch (Exception ex)
        {
            Fail(T("Workshop tag refresh failed"), ex);
            if (_tagSourceStatus != null && IsInstanceValid(_tagSourceStatus))
                _tagSourceStatus.Text = T("Workshop tag refresh failed");
        }
    }

    private List<WorkshopTagOption> MergeTagOptions(IEnumerable<WorkshopTagOption> observedTags)
    {
        var options = new Dictionary<string, WorkshopTagOption>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in observedTags)
        {
            var option = WorkshopTagCatalog.OptionForObservedTag(tag);
            if (option.Source == WorkshopTagSource.Custom)
                options.TryAdd(option.Value, option);
        }

        foreach (var tag in _tagSelection)
        {
            var option = WorkshopTagCatalog.OptionFor(tag);
            if (option.Source == WorkshopTagSource.Custom)
                options.TryAdd(option.Value, option);
        }

        return options.Values
            .OrderBy(TagSortKey)
            .ThenBy(tag => tag.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int TagSortKey(WorkshopTagOption tag)
    {
        var index = WorkshopTagCatalog.PageObservedTagIndex(tag.Value);
        return index >= 0 ? index : int.MaxValue;
    }

    private string FormatTagSourceStatus()
    {
        return _tagOptions.Count == 0
            ? T("Using official tag definitions.")
            : string.Format(T("{0} custom tags loaded."), _tagOptions.Count);
    }

    private string FormatTagSource(WorkshopTagSource source)
    {
        return source switch
        {
            WorkshopTagSource.Remote => T("Source: Steam query result"),
            WorkshopTagSource.WorkshopPage => T("Source: Workshop page definition"),
            WorkshopTagSource.Language => T("Source: Steam language tag"),
            _ => T("Source: saved custom tag")
        };
    }

    private void AddDependency(ulong id, WorkshopItemSummary? item)
    {
        if (_selected == null)
            return;

        if (item != null)
            _dependencyTitles[id] = item;
        WorkshopMetadataEditor.AddDependency(_selected, id);
        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        RebuildInlineDependencyList(metadata);
        RefreshChangedSlots("dependencies");
    }

    private void RemoveDependency(ulong id)
    {
        if (_selected == null)
            return;

        WorkshopMetadataEditor.RemoveDependency(_selected, id);
        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        RebuildInlineDependencyList(metadata);
        RefreshChangedSlots("dependencies");
    }

    private async Task ResolveDependencyTitlesAsync()
    {
        if (_selected == null)
            return;

        var selectedPath = _selected.Path;
        try
        {
            var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
            if (metadata.Dependencies.Count == 0)
                return;

            var missing = metadata.Dependencies.Where(id => !_dependencyTitles.ContainsKey(id)).ToArray();
            if (missing.Length == 0)
                return;

            var results = await SteamWorkshopLookup.GetItemsAsync(missing);
            if (_selected == null || !string.Equals(_selected.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                return;

            foreach (var item in results)
                _dependencyTitles[item.Id] = item;
            RebuildInlineDependencyList(metadata);
        }
        catch (Exception ex)
        {
            Fail(T("Dependency title lookup failed"), ex);
        }
    }

    private WorkshopUploadPlan BuildPlan(WorkshopUploadMode mode)
    {
        if (_selected == null)
            throw new InvalidOperationException(T("No mod selected."));

        return WorkshopUploadPlanner.Create(_selected, mode);
    }

    private List<(string Title, IReadOnlyList<string> Items)> BuildUploadSummarySections(WorkshopUploadPlan plan)
    {
        var sections = new List<(string Title, IReadOnlyList<string> Items)>();
        var mainUpdates = BuildMainUpdates(plan);
        var languageUpdates = BuildLanguageUpdates(plan);
        var separateUpdates = BuildSeparateUpdates(plan);
        var contentUpdates = BuildContentUpdates(plan);

        AddSection(T("Main Workshop item"), mainUpdates);
        AddSection(T("Language entries"), languageUpdates);
        AddSection(T("Separate Steam operations"), separateUpdates);
        AddSection(T("Content Package"), contentUpdates);

        if (!string.IsNullOrWhiteSpace(plan.Metadata.ChangeNote))
        {
            if (mainUpdates.Count > 0 || contentUpdates.Count > 0)
                AddSection(T("Change note"), [T("Will send with the main update")]);
            else if (plan.ChangedKeys.Count > 0)
                AddSection(T("Change note"), [T("Will send as changelog-only update")]);
        }

        return sections;

        void AddSection(string title, IReadOnlyList<string> items)
        {
            if (items.Count > 0)
                sections.Add((title, items));
        }
    }

    private string FormatUploadTaskDetail(WorkshopUploadPlan plan)
    {
        var changed = plan.ChangedKeys.Count == 0 ? T("No queued changes.") : FormatKeys(plan.ChangedKeys);
        var content = plan.Mode == WorkshopUploadMode.Full
            ? string.Format(T("{0} content files are included."), plan.ContentFiles.Count)
            : T("Content files are not included in this upload.");
        return $"{content} {string.Format(T("Queued changes: {0}"), changed)}";
    }

    private IReadOnlyList<string> BuildMainUpdates(WorkshopUploadPlan plan)
    {
        var rows = new List<string>();
        Add("title", T("Title"), plan.Metadata.Update.Title);
        Add("description", T("Description"), plan.Metadata.Update.Description);
        Add("visibility", T("Visibility"), plan.Metadata.Update.Visibility);
        Add("tags", T("Tags"), plan.Metadata.Update.Tags);
        Add("preview", T("Preview image"), plan.Metadata.Update.Preview);
        Add("additionalPreviews", T("Additional preview images"), plan.Metadata.Update.AdditionalPreviews);
        return rows;

        void Add(string key, string label, bool allowed)
        {
            if (allowed && plan.Changed(key))
                rows.Add(label);
        }
    }

    private IReadOnlyList<string> BuildLanguageUpdates(WorkshopUploadPlan plan)
    {
        if (!plan.Metadata.Update.Localized)
            return [];

        var rows = new List<string>();
        foreach (var language in plan.Metadata.Localized.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            var fields = new List<string>();
            if (plan.Changed($"localized:{language}:title"))
                fields.Add(T("Title"));
            if (plan.Changed($"localized:{language}:description"))
                fields.Add(T("Description"));
            if (fields.Count > 0)
                rows.Add($"{FormatLanguage(language)}: {string.Join(", ", fields)}");
        }

        return rows;
    }

    private IReadOnlyList<string> BuildSeparateUpdates(WorkshopUploadPlan plan)
    {
        var rows = new List<string>();
        if (plan.Metadata.Update.Dependencies && plan.Changed("dependencies"))
            rows.Add(T("Dependencies"));
        return rows;
    }

    private IReadOnlyList<string> BuildContentUpdates(WorkshopUploadPlan plan)
    {
        if (plan.Mode != WorkshopUploadMode.Full)
            return [];

        var rows = new List<string>();
        if (!plan.Metadata.Update.Content)
            return rows;

        if (plan.Metadata.Update.ForceContent)
            rows.Add(T("Content files (forced)"));
        else if (plan.Changed("content"))
            rows.Add(T("Content files"));
        if (plan.WillUploadContent &&
            plan.Metadata.Update.GameVersions &&
            (!string.IsNullOrWhiteSpace(plan.Metadata.MinBranch) ||
             !string.IsNullOrWhiteSpace(plan.Metadata.MaxBranch)))
            rows.Add(T("Supported game versions"));
        return rows;
    }

    private string FormatWorkshopId(WorkshopUploadPlan plan)
    {
        var id = plan.Metadata.WorkshopItemId ?? plan.State.WorkshopItemId;
        return id?.ToString() ?? T("New item");
    }

    private bool IsChecked(string key)
    {
        return _updateChecks.TryGetValue(key, out var value) && value;
    }

    private void SetBusy(bool busy)
    {
        SetInteractionEnabled(_workspaceHost, !busy);
        SetInteractionEnabled(_modList, !busy);
    }

    private static void SetInteractionEnabled(Node node, bool enabled)
    {
        foreach (var child in node.GetChildren())
        {
            switch (child)
            {
                case Button button:
                    button.Disabled = !enabled;
                    break;
                case LineEdit line:
                    line.Editable = enabled;
                    break;
                case TextEdit text:
                    text.Editable = enabled;
                    break;
            }

            SetInteractionEnabled(child, enabled);
        }
    }

    private WorkshopStatusPill CreateChangeBadge(string key)
    {
        var (text, tone) = ResolveChangeBadge(key);
        var pill = WorkshopStatusPill.CreateCompact(text, tone);
        if (!_changeBadges.TryGetValue(key, out var list))
        {
            list = [];
            _changeBadges[key] = list;
        }

        list.Add(pill);
        return pill;
    }

    private (string Text, WorkshopStatusTone Tone) ResolveChangeBadge(string key)
    {
        if (_detectedChanges == null)
            return (T("Unknown"), WorkshopStatusTone.Neutral);

        if (key.Equals("content", StringComparison.OrdinalIgnoreCase))
        {
            if (_selected == null)
                return (T("Unknown"), WorkshopStatusTone.Neutral);
            var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
            var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                        new WorkshopUploadState();
            var diff = GetOrComputeContentDiff(_selected, metadata, state);
            return diff.HasChanges
                ? (FormatContentShortDiff(diff), WorkshopStatusTone.Warning)
                : (T("Unchanged"), WorkshopStatusTone.Positive);
        }

        var compareKey = ResolveChangeKeyForCurrentLanguage(key);
        if (compareKey.Equals("localized", StringComparison.OrdinalIgnoreCase))
        {
            var count = CountChangedLanguages();
            return count > 0
                ? (string.Format(T("{0} languages changed"), count), WorkshopStatusTone.Warning)
                : (T("Unchanged"), WorkshopStatusTone.Positive);
        }

        return _detectedChanges.Contains(compareKey)
            ? (T("Changed"), WorkshopStatusTone.Warning)
            : (T("Unchanged"), WorkshopStatusTone.Positive);
    }

    private string ResolveChangeKeyForCurrentLanguage(string key)
    {
        if ((key.Equals("title", StringComparison.OrdinalIgnoreCase) ||
             key.Equals("description", StringComparison.OrdinalIgnoreCase)) &&
            !string.Equals(_metadataLanguage, "english", StringComparison.OrdinalIgnoreCase))
            return $"localized:{_metadataLanguage}:{key}";

        return key;
    }

    private int CountChangedLanguages()
    {
        if (_detectedChanges == null)
            return 0;

        var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_detectedChanges.Contains("title") || _detectedChanges.Contains("description"))
            languages.Add("english");
        foreach (var change in _detectedChanges)
        {
            const string prefix = "localized:";
            if (!change.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var rest = change[prefix.Length..];
            var separator = rest.IndexOf(':', StringComparison.Ordinal);
            if (separator > 0)
                languages.Add(rest[..separator]);
        }

        return languages.Count;
    }

    private void RefreshChangedSlots(params string[] keys)
    {
        if (_selected == null || _detectedChanges == null || keys.Length == 0)
            return;

        var changedLanguageState = false;
        foreach (var rawKey in keys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(rawKey))
                continue;

            var key = ResolveChangeKeyForCurrentLanguage(rawKey);
            changedLanguageState |= RefreshDetectedChangeKey(key);
            RefreshChangeBadge(rawKey);
            if (!string.Equals(key, rawKey, StringComparison.OrdinalIgnoreCase))
                RefreshChangeBadge(key);
        }

        if (keys.Any(key => key.Equals("title", StringComparison.OrdinalIgnoreCase) ||
                            key.Equals("description", StringComparison.OrdinalIgnoreCase) ||
                            key.StartsWith("localized:", StringComparison.OrdinalIgnoreCase)))
        {
            RefreshChangeBadge("localized");
            if (changedLanguageState)
                RefreshLanguageChoiceLabels();
        }

        RefreshHeaderChangesSummary();
        RefreshScopeChipTexts();
    }

    private bool RefreshDetectedChangeKey(string key)
    {
        if (_selected == null || _detectedChanges == null)
            return false;

        var fingerprint = ComputeCurrentFingerprint(key);
        if (fingerprint == null)
            return false;

        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                    new WorkshopUploadState();
        var changed = !state.Fingerprints.TryGetValue(key, out var old) ||
                      !string.Equals(old, fingerprint, StringComparison.Ordinal);
        return changed ? _detectedChanges.Add(key) : _detectedChanges.Remove(key);
    }

    private string? ComputeCurrentFingerprint(string key)
    {
        if (_selected == null)
            return null;

        if (TryParseLocalizedChangeKey(key, out var language, out var field))
            return ComputeLocalizedFingerprint(language, field);

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        return key.ToLowerInvariant() switch
        {
            "title" => WorkshopFingerprint.Text(string.IsNullOrWhiteSpace(_title?.Text)
                ? metadata.Title
                : _title.Text.Trim()),
            "description" => WorkshopFingerprint.Text(string.IsNullOrWhiteSpace(_description?.Text)
                ? metadata.Description
                : MarkdownToSteamBbCode.Convert(_description.Text, metadata.MarkdownConversion)),
            "visibility" => WorkshopFingerprint.Text(_visibilityValue),
            "tags" => WorkshopFingerprint.Text(string.Join('\n',
                _tagSelection.Order(StringComparer.OrdinalIgnoreCase))),
            "dependencies" => WorkshopFingerprint.Text(string.Join('\n',
                metadata.Dependencies.Order())),
            "gameversions" => WorkshopFingerprint.Text(FormatGameVersionFingerprintText()),
            "preview" => WorkshopFingerprint.File(WorkshopPaths.PreviewFile(_selected.Path)),
            "additionalpreviews" => WorkshopUploadPlanner.BuildAdditionalPreviewFingerprint(_selected, metadata),
            _ => null
        };
    }

    private string? ComputeLocalizedFingerprint(string language, string field)
    {
        if (_selected == null)
            return null;

        LocalizedWorkshopText? text;
        if (string.Equals(language, _metadataLanguage, StringComparison.OrdinalIgnoreCase))
            text = new LocalizedWorkshopText
            {
                Title = string.IsNullOrWhiteSpace(_title?.Text) ? null : _title.Text.Trim(),
                Description = string.IsNullOrWhiteSpace(_description?.Text)
                    ? null
                    : MarkdownToSteamBbCode.Convert(
                        _description.Text,
                        WorkshopMetadataEditor.LoadOrCreate(_selected).MarkdownConversion)
            };
        else
            text = WorkshopTemplateService.LoadEffectiveMetadata(_selected)
                .Localized.GetValueOrDefault(language);

        return field.ToLowerInvariant() switch
        {
            "title" => WorkshopFingerprint.Text(text?.Title),
            "description" => WorkshopFingerprint.Text(text?.Description),
            _ => null
        };
    }

    private string FormatGameVersionFingerprintText()
    {
        var (min, max) = ResolveGameVersionRange();
        return $"{min}\n{max}";
    }

    private (string? Min, string? Max) ResolveGameVersionRange()
    {
        var selectedMin = BlankToNull(_gameVersionMinSelection);
        var selectedMax = BlankToNull(_gameVersionMaxSelection);
        return (selectedMin, selectedMax);
    }

    private static bool TryParseLocalizedChangeKey(string key, out string language, out string field)
    {
        language = string.Empty;
        field = string.Empty;
        const string prefix = "localized:";
        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var rest = key[prefix.Length..];
        var separator = rest.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || separator == rest.Length - 1)
            return false;

        language = rest[..separator];
        field = rest[(separator + 1)..];
        return true;
    }

    private void RefreshChangeBadge(string key)
    {
        if (!_changeBadges.TryGetValue(key, out var pills))
            return;

        var (text, tone) = ResolveChangeBadge(key);
        foreach (var pill in pills.Where(IsInstanceValid))
            pill.SetState(text, tone);
    }

    private void RefreshChangeState()
    {
        if (_selected == null)
            return;

        _cachedContentDiff = null;
        _detectedChanges = TryDetectMetadataChanges(_selected);
        RefreshAllChangeIndicators();
    }

    private void RefreshAllChangeIndicators()
    {
        foreach (var (key, pills) in _changeBadges)
        {
            var (text, tone) = ResolveChangeBadge(key);
            foreach (var pill in pills.Where(IsInstanceValid))
                pill.SetState(text, tone);
        }

        RefreshLanguageChoiceLabels();
        RefreshHeaderChangesSummary();
        RefreshScopeChipTexts();
    }

    private void RefreshHeaderChangesSummary()
    {
        if (_headerChangesPill == null || !IsInstanceValid(_headerChangesPill) || _selected == null)
            return;

        var metadataCount = _detectedChanges?.Count ?? 0;
        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                    new WorkshopUploadState();
        var contentDiff = GetOrComputeContentDiff(_selected, metadata, state);
        var contentChangedCount = contentDiff.NewCount + contentDiff.ModifiedCount + contentDiff.DeletedFiles.Length;

        if (metadataCount == 0 && contentChangedCount == 0)
        {
            _headerChangesPill.SetState(T("Up to date"), WorkshopStatusTone.Positive,
                T("No local metadata or content changes compared with the baseline."));
            return;
        }

        var parts = new List<string>();
        if (metadataCount > 0)
            parts.Add(string.Format(T("{0} info"), metadataCount));
        if (contentChangedCount > 0)
            parts.Add(string.Format(T("{0} files"), contentChangedCount));
        var summary = string.Join(" · ", parts);
        _headerChangesPill.SetState(
            string.Format(T("Pending: {0}"), summary),
            WorkshopStatusTone.Warning,
            string.Format(T("Pending changes — {0}"), summary));
    }

    private void RefreshScopeChipTexts()
    {
        if (_selected == null || _scopeToggleChips.Count == 0)
            return;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                    new WorkshopUploadState();
        var contentDiff = GetOrComputeContentDiff(_selected, metadata, state);

        var labels = new Dictionary<string, (string Label, string? OverrideStatus)>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = (T("Title"), null),
            ["description"] = (T("Description"), null),
            ["visibility"] = (T("Visibility"), null),
            ["tags"] = (T("Tags"), null),
            ["preview"] = (T("Preview image"), null),
            ["additionalPreviews"] = (T("Additional preview images"), null),
            ["dependencies"] = (T("Dependencies"), null),
            ["content"] = (T("Content Package"), FormatContentShortDiff(contentDiff))
        };

        foreach (var (key, chip) in _scopeToggleChips)
        {
            if (!IsInstanceValid(chip) || !labels.TryGetValue(key, out var info))
                continue;

            chip.Text = FormatScopeChipText(key, info.Label, info.OverrideStatus);
            ModSettingsUiControlTheming.ApplySettingsToggleButtonStyle(chip, chip.ButtonPressed, false);
            chip.AddThemeFontSizeOverride("font_size", 13);
        }
    }

    private void RefreshLanguageChoiceLabels()
    {
        if (_selected == null || _metadataLanguageSelect == null || !IsInstanceValid(_metadataLanguageSelect))
            return;

        _loadingMetadataLanguage = true;
        try
        {
            _metadataLanguageSelect.SetOptions(GetMetadataLanguageChoices(_selected).ToArray(), _metadataLanguage);
        }
        finally
        {
            _loadingMetadataLanguage = false;
        }
    }

    private void TrackDraftChanges(LineEdit line, params string[] keys)
    {
        line.TextChanged += _ => MarkDraftTextDirty(keys);
        line.FocusExited += CommitDraftTextIfDirty;
    }

    private void TrackDraftChanges(TextEdit text, params string[] keys)
    {
        text.TextChanged += () => MarkDraftTextDirty(keys);
        text.FocusExited += CommitDraftTextIfDirty;
    }

    private static HashSet<string>? TryDetectMetadataChanges(LocalModInfo mod)
    {
        try
        {
            return WorkshopUploadPlanner.Create(mod, WorkshopUploadMode.MetadataOnly).ChangedKeys;
        }
        catch (Exception ex)
        {
            Main.Logger.Warn($"Could not detect metadata changes for {mod.Id}: {ex.Message}");
            return null;
        }
    }

    private void UpdateSteamUploadProgress(WorkshopUploadProgress progress)
    {
        if (!_taskOverlay.IsActive)
            return;

        var message = progress.Operation switch
        {
            WorkshopUploadProgressOperation.LocalizedUpdate when !string.IsNullOrWhiteSpace(progress.Language) =>
                string.Format(T("Submitting localized text to Steam Workshop ({0})..."), progress.Language),
            _ => _activeUploadMode == WorkshopUploadMode.MetadataOnly
                ? T("Submitting metadata to Steam Workshop...")
                : T("Submitting content and metadata to Steam Workshop...")
        };
        var detail = $"{T("Status")}: {FormatSteamUploadStatus(progress.Status)}\n{FormatSteamUploadBytes(progress)}";
        _taskOverlay.UpdateProgress(message, detail, ResolveSteamUploadPercent(progress));
    }

    private double ResolveSteamUploadPercent(WorkshopUploadProgress progress)
    {
        if (progress.BytesTotal == 0)
            return _taskOverlay.CurrentProgress;

        return Math.Clamp(progress.BytesProcessed * 100d / progress.BytesTotal, 0d, 100d);
    }

    private string FormatSteamUploadBytes(WorkshopUploadProgress progress)
    {
        if (progress.BytesTotal > 0)
        {
            var percent = ResolveSteamUploadPercent(progress);
            return string.Format(
                T("{0} / {1} ({2:0.#}%)"),
                FormatBytes(progress.BytesProcessed),
                FormatBytes(progress.BytesTotal),
                percent);
        }

        return progress.BytesProcessed > 0
            ? string.Format(T("Uploaded: {0}"), FormatBytes(progress.BytesProcessed))
            : T("Waiting for Steam progress data.");
    }

    private string FormatSteamUploadStatus(WorkshopItemUpdateProgressStatus status)
    {
        return status switch
        {
            WorkshopItemUpdateProgressStatus.PreparingConfig => T("Preparing update metadata"),
            WorkshopItemUpdateProgressStatus.PreparingContent => T("Preparing content files"),
            WorkshopItemUpdateProgressStatus.UploadingContent => T("Uploading content files"),
            WorkshopItemUpdateProgressStatus.UploadingPreviewFile => T("Uploading preview image"),
            WorkshopItemUpdateProgressStatus.CommittingChanges => T("Committing Steam Workshop changes"),
            _ => T("Waiting for Steam progress data")
        };
    }

    private void ShowInfoToast(string body, string title, ulong? workshopItemId = null)
    {
        var displayBody = workshopItemId == null
            ? body
            : $"{body} {T("Click to open the Workshop page.")}";
        RitsuToastService.Show(new RitsuToastRequest(
            displayBody,
            title,
            null,
            RitsuToastLevel.Info,
            ToastDurationSeconds,
            workshopItemId == null ? null : () => OpenWorkshopPage(workshopItemId)));
    }

    private static void ShowWarningToast(string body, string title)
    {
        RitsuToastService.Show(new RitsuToastRequest(
            body,
            title,
            null,
            RitsuToastLevel.Warning,
            ToastDurationSeconds));
    }

    private static void ShowErrorToast(string body, string title)
    {
        RitsuToastService.Show(new RitsuToastRequest(
            body,
            title,
            null,
            RitsuToastLevel.Error,
            ToastDurationSeconds));
    }

    private void OpenCurrentWorkshopPage()
    {
        OpenWorkshopPage(ResolveCurrentWorkshopItemId());
    }

    private Button CreateOpenWorkshopButton(bool compact = false)
    {
        Button button = compact
            ? WorkshopUiTheme.CreateCompactButton(T("Open Workshop Page"), OpenCurrentWorkshopPage)
            : WorkshopUiTheme.CreateActionButton(T("Open Workshop Page"), OpenCurrentWorkshopPage);
        _openWorkshopButtons.Add(button);
        button.Disabled = ResolveCurrentWorkshopItemId() == null;
        return button;
    }

    private void UpdateWorkshopPageButtons()
    {
        var disabled = ResolveCurrentWorkshopItemId() == null;
        foreach (var button in _openWorkshopButtons.Where(IsInstanceValid))
            button.Disabled = disabled;
        if (_unbindButton != null && IsInstanceValid(_unbindButton))
            _unbindButton.Disabled = disabled;
        UpdateUploadPermissionControls();
    }

    private void OpenWorkshopPage(ulong? itemId)
    {
        if (itemId == null || itemId.Value == 0)
        {
            ShowErrorToast(T("No Workshop item id is bound."), T("Open Workshop Page"));
            return;
        }

        OpenExternalUrl($"https://steamcommunity.com/sharedfiles/filedetails/?id={itemId.Value}");
    }

    private ulong? ResolveCurrentWorkshopItemId()
    {
        if (_workshopId != null && IsInstanceValid(_workshopId) && ulong.TryParse(_workshopId.Text.Trim(), out var editId))
            return editId;

        if (_selected == null)
            return null;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        if (metadata.WorkshopItemId != null)
            return metadata.WorkshopItemId;
        return WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path))?.WorkshopItemId;
    }

    private string FormatDependency(ulong id)
    {
        return _dependencyTitles.TryGetValue(id, out var item)
            ? $"{item.Title} ({id})"
            : id.ToString();
    }
}
