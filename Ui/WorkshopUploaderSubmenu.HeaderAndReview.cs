using Godot;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Icons;
using STS2RitsuLib.Ui.Shell;
using STS2RitsuLib.Ui.Shell.Theme;
using STS2RitsuLib.Ui.Toast;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopUploaderSubmenu
{
    private Control BuildStickyModHeader(LocalModInfo mod, WorkshopMetadata metadata, WorkshopUploadState state)
    {
        var (card, body) = WorkshopUiTheme.CreateCard(10, 6);
        body.AddThemeConstantOverride("separation", 4);

        // Top row: Mod Name + ID/LoadState pills on left; primary external actions on right
        var topRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        topRow.AddThemeConstantOverride("separation", 6);

        var title = WorkshopUiTheme.CreateTitleLabel(mod.Name, 18);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        topRow.AddChild(title);

        topRow.AddChild(WorkshopStatusPill.CreateCompact(mod.Id, WorkshopStatusTone.Neutral));
        topRow.AddChild(WorkshopStatusPill.CreateCompact(
            FormatModLoadState(mod),
            ResolveModLoadStateTone(mod)));

        var syncButton = WorkshopUiTheme.CreateCompactButton(T("Sync Remote Info"), () => _ = SyncBoundWorkshopAsync(),
            0f, 28f);
        _openWorkshopButtons.Add(syncButton);
        topRow.AddChild(syncButton);

        var openWorkshopButton = CreateOpenWorkshopButton(compact: true);
        topRow.AddChild(openWorkshopButton);

        var moreActions = new ModSettingsActionsButton(() => BuildHeaderOverflowActions(mod))
        {
            CustomMinimumSize = new Vector2(28f, 28f)
        };
        moreActions.TooltipText = T("More actions");
        topRow.AddChild(moreActions);

        body.AddChild(topRow);

        // Second row: Workshop Item ID binding bar + quick status pills
        var bindingRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        bindingRow.AddThemeConstantOverride("separation", 6);

        var idCaption = WorkshopUiTheme.CreateSecondaryLabel(T("Workshop ID"), false);
        idCaption.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        bindingRow.AddChild(idCaption);

        var initialIdText = metadata.WorkshopItemId?.ToString() ?? state.WorkshopItemId?.ToString() ?? "";
        _workshopId = WorkshopUiTheme.CreateLineEdit(initialIdText, T("New item (unbound)"), 150f, 28f);
        _workshopId.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _workshopId.CustomMinimumSize = new Vector2(156f, 28f);
        _workshopId.TextChanged += _ =>
        {
            UpdateWorkshopPageButtons();
            MarkDraftTextDirty();
        };
        _workshopId.FocusExited += () =>
        {
            CommitDraftTextIfDirty();
            _ = RefreshUploadPermissionAsync();
            _ = RefreshReviewStatusAsync(false);
        };
        bindingRow.AddChild(_workshopId);

        var copyIdButton = WorkshopUiTheme.CreateIconButton(
            RitsuUiGlyph.Copy,
            T("Copy Workshop ID"),
            () =>
            {
                var id = ResolveCurrentWorkshopItemId();
                if (id is null or 0)
                    return;
                DisplayServer.ClipboardSet(id.Value.ToString());
                RitsuToastService.ShowInfo(
                    string.Format(T("Copied Workshop ID {0}."), id.Value),
                    T("Workshop Uploader"));
            },
            size: 28f,
            iconSize: 14);
        _openWorkshopButtons.Add(copyIdButton);
        bindingRow.AddChild(copyIdButton);

        bindingRow.AddChild(WorkshopUiTheme.CreateCompactButton(T("Bind Remote"), OpenBindModal, 0f, 28f));

        _unbindButton = WorkshopUiTheme.CreateCompactButton(T("Unbind"), () =>
        {
            if (_workshopId == null)
                return;
            _workshopId.Text = "";
            SaveMetadata();
            if (_selected != null)
                _reviewCache.Remove(_selected.Path);
            UpdateWorkshopPageButtons();
            RebuildModList();
            _ = RefreshUploadPermissionAsync();
            _ = RefreshReviewStatusAsync(false);
        }, 0f, 28f);
        bindingRow.AddChild(_unbindButton);

        var spacer = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        bindingRow.AddChild(spacer);

        _headerReviewPill = WorkshopStatusPill.CreateCompact(T("Review: ..."), WorkshopStatusTone.Neutral);
        _headerReviewPill.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                SwitchWorkspaceTab(0);
        };
        _headerReviewPill.MouseDefaultCursorShape = CursorShape.PointingHand;
        bindingRow.AddChild(_headerReviewPill);

        _headerPermissionPill = WorkshopStatusPill.CreateCompact(T("Checking..."), WorkshopStatusTone.Neutral);
        bindingRow.AddChild(_headerPermissionPill);

        _headerChangesPill = WorkshopStatusPill.CreateCompact(T("Checking..."), WorkshopStatusTone.Neutral);
        bindingRow.AddChild(_headerChangesPill);

        body.AddChild(bindingRow);

        // Subtle metadata line (local path + last uploaded timestamp)
        var metaRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        metaRow.AddThemeConstantOverride("separation", 8);

        var pathLabel = WorkshopUiTheme.CreateHintLabel(mod.Path, false, trimEllipsis: true);
        pathLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        pathLabel.TooltipText = mod.Path;
        metaRow.AddChild(pathLabel);

        _headerLastUploadLabel = WorkshopUiTheme.CreateHintLabel(FormatLastUploaded(state.LastUploadedUtc), false);
        _headerLastUploadLabel.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _headerLastUploadLabel.HorizontalAlignment = HorizontalAlignment.Right;
        metaRow.AddChild(_headerLastUploadLabel);

        body.AddChild(metaRow);
        return card;
    }

    private IReadOnlyList<ModSettingsMenuAction> BuildHeaderOverflowActions(LocalModInfo mod)
    {
        var hasItem = ResolveCurrentWorkshopItemId() is > 0;
        return
        [
            new ModSettingsMenuAction(
                T("Check Review Status"),
                hasItem,
                () => _ = RefreshReviewStatusAsync(true)),
            new ModSettingsMenuAction(
                T("Refresh Remote Baseline"),
                hasItem,
                () =>
                {
                    var itemId = ResolveCurrentWorkshopItemId();
                    if (itemId is > 0)
                        _ = RefreshRemoteBaselineAsync(mod, itemId.Value, true);
                }),
            new ModSettingsMenuAction(
                T("Copy Local Mod Folder Path"),
                !string.IsNullOrWhiteSpace(mod.Path),
                () =>
                {
                    DisplayServer.ClipboardSet(mod.Path);
                    RitsuToastService.ShowInfo(
                        T("Copied local mod folder path to clipboard."),
                        T("Workshop Uploader"));
                }),
            new ModSettingsMenuAction(
                T("Open Mod Rules"),
                true,
                OpenModRulesPage)
        ];
    }

    private Control BuildPublishAndReviewTab(LocalModInfo mod, WorkshopMetadata metadata, WorkshopUploadState state)
    {
        var page = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        page.AddThemeConstantOverride("separation", 7);

        page.AddChild(BuildReviewStatusCard());
        page.AddChild(BuildUploadScopeCard(mod, metadata, state));
        page.AddChild(BuildChangelogAndOptionsCard(mod));

        return page;
    }

    private Control BuildReviewStatusCard()
    {
        var (card, body) = WorkshopUiTheme.CreateCard(10, 7);
        body.AddThemeConstantOverride("separation", 5);

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 6);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Workshop Review Status")));

        var rulesLink = WorkshopUiTheme.CreateLinkButton(
            T("Mod Rules"),
            OpenModRulesPage,
            WorkshopReviewStatusParser.RulesPageUrl);
        rulesLink.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        header.AddChild(rulesLink);

        _reviewCardPill = WorkshopStatusPill.CreateCompact(T("Checking..."), WorkshopStatusTone.Neutral);
        header.AddChild(_reviewCardPill);

        var recheckButton = WorkshopUiTheme.CreateIconButton(
            RitsuUiGlyph.Refresh,
            T("Recheck review status"),
            () => _ = RefreshReviewStatusAsync(true),
            size: 26f,
            iconSize: 13);
        header.AddChild(recheckButton);
        body.AddChild(header);

        var (bannerPanel, bannerBar, bannerBody) = WorkshopUiTheme.CreateAccentBanner(WorkshopStatusTone.Neutral, 8, 5);
        _reviewBannerPanel = bannerPanel;
        _reviewBannerBar = bannerBar;

        _reviewHeadlineLabel = WorkshopUiTheme.CreateStrongLabel(T("Checking review status..."), true);
        _reviewDetailLabel = WorkshopUiTheme.CreateSecondaryLabel(
            T("Uploads are checked by MegaCrit before players can download them."), true);
        _reviewRulesContainer = new VBoxContainer
        {
            Visible = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _reviewRulesContainer.AddThemeConstantOverride("separation", 3);

        bannerBody.AddChild(_reviewHeadlineLabel);
        bannerBody.AddChild(_reviewDetailLabel);
        bannerBody.AddChild(_reviewRulesContainer);
        body.AddChild(bannerPanel);

        // Local-modified warning banner (shown when local files differ from queried uploaded build)
        var (diffBanner, diffBar, diffBody) = WorkshopUiTheme.CreateAccentBanner(WorkshopStatusTone.Warning, 8, 5);
        _reviewLocalDiffBanner = diffBanner;
        _reviewLocalDiffBar = diffBar;
        _reviewLocalDiffBanner.Visible = false;
        _reviewLocalDiffLabel = WorkshopUiTheme.CreateSecondaryLabel(
            T("Local content files have changed since the checked build. Upload content to submit the latest files for review."),
            true);
        diffBody.AddChild(_reviewLocalDiffLabel);
        body.AddChild(diffBanner);

        // Footer metadata row (source, updated time, short content hash + copy button)
        var metaRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        metaRow.AddThemeConstantOverride("separation", 6);

        _reviewMetaLabel = WorkshopUiTheme.CreateHintLabel("", false, trimEllipsis: true);
        _reviewMetaLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        metaRow.AddChild(_reviewMetaLabel);

        _reviewCopyKeyButton = WorkshopUiTheme.CreateIconButton(
            RitsuUiGlyph.Copy,
            T("Copy content key"),
            () =>
            {
                if (string.IsNullOrWhiteSpace(_lastDisplayedReviewContentKey))
                    return;
                DisplayServer.ClipboardSet(_lastDisplayedReviewContentKey);
                RitsuToastService.ShowInfo(T("Copied content key to clipboard."), T("Review status"));
            },
            size: 24f,
            iconSize: 12);
        _reviewCopyKeyButton.Visible = false;
        metaRow.AddChild(_reviewCopyKeyButton);

        body.AddChild(metaRow);
        return card;
    }

    private Control BuildUploadScopeCard(LocalModInfo mod, WorkshopMetadata metadata, WorkshopUploadState state)
    {
        var (card, body) = WorkshopUiTheme.CreateCard(10, 7);
        body.AddThemeConstantOverride("separation", 5);

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);

        var scopeHeading = WorkshopUiTheme.CreateSectionHeading(T("Upload Scope & Pending Changes"));
        scopeHeading.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        header.AddChild(scopeHeading);

        var scopeHintText =
            T("Toggle which sections are included when uploading. Highlighted items are enabled for the next upload.");
        var scopeHint = WorkshopUiTheme.CreateHintLabel(scopeHintText, false, trimEllipsis: true);
        scopeHint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scopeHint.TooltipText = scopeHintText;
        header.AddChild(scopeHint);

        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Select Changed"), SelectChangedUploadFields, 0f, 26f));
        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Select All"), () => SetAllUploadFields(true), 0f, 26f));
        body.AddChild(header);

        var grid = new GridContainer
        {
            Columns = 4,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 5);

        var contentDiff = _cachedContentDiff ?? ComputeContentDiffSummary(mod, metadata, state);
        var items = new (string Key, string Label, string? OverrideStatus)[]
        {
            ("title", T("Title"), null),
            ("description", T("Description"), null),
            ("visibility", T("Visibility"), null),
            ("tags", T("Tags"), null),
            ("preview", T("Preview image"), null),
            ("additionalPreviews", T("Additional preview images"), null),
            ("dependencies", T("Dependencies"), null),
            ("content", T("Content Package"), FormatContentShortDiff(contentDiff))
        };

        foreach (var (key, label, overrideStatus) in items)
        {
            var initialEnabled = IsChecked(key);
            var chip = ModSettingsUiControlTheming.CreateSettingsToggleButton(
                FormatScopeChipText(key, label, overrideStatus),
                initialEnabled);
            chip.CustomMinimumSize = new Vector2(0f, 30f);
            chip.AddThemeFontSizeOverride("font_size", 13);
            chip.Toggled += toggled =>
            {
                if (IsChecked(key) == toggled)
                    return;
                SetUpdateFieldEnabled(key, toggled);
            };
            _scopeToggleChips[key] = chip;
            RegisterUpdateCheckSyncer(key, enabled =>
            {
                if (IsInstanceValid(chip) && chip.ButtonPressed != enabled)
                    chip.SetPressedNoSignal(enabled);
                if (IsInstanceValid(chip))
                {
                    ModSettingsUiControlTheming.ApplySettingsToggleButtonStyle(chip, enabled, false);
                    chip.AddThemeFontSizeOverride("font_size", 13);
                }
            });
            grid.AddChild(chip);
        }

        body.AddChild(grid);
        return card;
    }

    private Control BuildChangelogAndOptionsCard(LocalModInfo mod)
    {
        var (card, body) = WorkshopUiTheme.CreateCard(10, 7);
        card.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddThemeConstantOverride("separation", 5);

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);

        var heading = WorkshopUiTheme.CreateSectionHeading(T("Changelog & Upload Options"));
        heading.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        header.AddChild(heading);

        var hintText =
            T("Leave empty to skip the changelog. Steam change notes are submitted once per update and are not localized.");
        var hint = WorkshopUiTheme.CreateHintLabel(hintText, false, trimEllipsis: true);
        hint.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        hint.TooltipText = hintText;
        header.AddChild(hint);
        body.AddChild(header);

        _changeNote = WorkshopUiTheme.CreateTextEdit(
            ReadText(WorkshopPaths.ChangeNoteMarkdownFile(mod.Path), ""),
            minHeight: 190f,
            fontSize: 15);
        TrackDraftChanges(_changeNote);
        body.AddChild(_changeNote);

        var optionsGrid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        optionsGrid.AddThemeConstantOverride("h_separation", 16);
        optionsGrid.AddThemeConstantOverride("v_separation", 4);

        optionsGrid.AddChild(WorkshopUiTheme.CreateLabeledToggle(
            T("Open Workshop page after upload"),
            _autoOpenWorkshopAfterUpload,
            value =>
            {
                _autoOpenWorkshopAfterUpload = value;
                SaveDraftMetadata();
            }));

        optionsGrid.AddChild(WorkshopUiTheme.CreateLabeledToggle(
            T("Always upload content files"),
            _forceContentUpload,
            value =>
            {
                _forceContentUpload = value;
                SaveDraftMetadata();
            }));

        body.AddChild(optionsGrid);
        return card;
    }

    private void CancelReviewCheck()
    {
        _reviewCheckSerial++;
        if (_activeSingleReviewPath != null)
        {
            _reviewCheckingPaths.Remove(_activeSingleReviewPath);
            _activeSingleReviewPath = null;
        }

        if (_reviewCheckCts == null)
            return;

        try
        {
            _reviewCheckCts.Cancel();
        }
        catch
        {
            // Ignore cancellation errors during teardown.
        }
        finally
        {
            _reviewCheckCts.Dispose();
            _reviewCheckCts = null;
        }
    }

    private void CancelBatchReviewCheck()
    {
        var cts = _batchReviewCts;
        _batchReviewCts = null;
        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
                // Ignore cancellation errors during teardown.
            }
        }

        if (_checkAllReviewsButton != null && IsInstanceValid(_checkAllReviewsButton))
        {
            _checkAllReviewsButton.Disabled = false;
            WorkshopUiTheme.SetButtonText(_checkAllReviewsButton, T("Check All Reviews"), isCompact: true);
        }
    }

    private async Task CheckAllReviewStatusesAsync()
    {
        CancelBatchReviewCheck();

        var targets = _mods
            .Select(mod => (Mod: mod, ItemId: ReadStoredWorkshopId(mod.Path)))
            .Where(entry => entry.ItemId is > 0)
            .ToList();

        if (targets.Count == 0)
        {
            var emptyMessage = T("No bound mods to check.");
            SetActivity(emptyMessage);
            if (_activityLabel == null || !IsInstanceValid(_activityLabel))
                RitsuToastService.ShowInfo(emptyMessage, T("Review status"));
            return;
        }

        var cts = new CancellationTokenSource();
        _batchReviewCts = cts;
        var token = cts.Token;

        if (_checkAllReviewsButton != null && IsInstanceValid(_checkAllReviewsButton))
        {
            _checkAllReviewsButton.Disabled = true;
            WorkshopUiTheme.SetButtonText(_checkAllReviewsButton, T("Checking..."), isCompact: true);
        }

        var checkedCount = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var (mod, itemId) = targets[index];
                if (itemId is null or 0)
                    continue;

                SetActivity(string.Format(T("Checking review status ({0}/{1})..."), index + 1, targets.Count));
                _reviewCheckingPaths.Add(mod.Path);
                if (IsInstanceValid(this) && IsInstanceValid(_modList))
                    RebuildModList();

                try
                {
                    var result = await WorkshopReviewService.CheckAsync(
                        mod,
                        itemId.Value,
                        forceRefresh: false,
                        approvedOnlyCache: true,
                        cancellationToken: token);
                    token.ThrowIfCancellationRequested();

                    _reviewCache[mod.Path] = result;
                    checkedCount++;
                    if (_selected != null &&
                        string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
                        ApplyReviewResultToUi(result);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Main.Logger.Warn($"[ReviewStatus] Batch check failed for {mod.Id}: {ex}");
                    var failed = new WorkshopReviewCheckResult(
                        WorkshopReviewQueryStatus.Unreachable,
                        WorkshopReviewStatusParser.Unreadable,
                        itemId,
                        null,
                        WorkshopReviewKeySource.None,
                        null,
                        false,
                        DateTimeOffset.UtcNow);
                    _reviewCache[mod.Path] = failed;
                    checkedCount++;
                    if (_selected != null &&
                        string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
                        ApplyReviewResultToUi(failed);
                }
                finally
                {
                    if (!string.Equals(_activeSingleReviewPath, mod.Path, StringComparison.OrdinalIgnoreCase))
                        _reviewCheckingPaths.Remove(mod.Path);
                    if (IsInstanceValid(this) && IsInstanceValid(_modList))
                        RebuildModList();
                }
            }

            if (!token.IsCancellationRequested)
            {
                var summary = string.Format(T("Checked review status for {0} bound mod(s)."), checkedCount);
                SetActivity(summary, WorkshopStatusTone.Positive);
                if (_activityLabel == null || !IsInstanceValid(_activityLabel))
                    RitsuToastService.ShowInfo(summary, T("Review status"));
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by rescan, submenu close, or a newer batch request.
        }
        finally
        {
            if (ReferenceEquals(_batchReviewCts, cts))
            {
                _batchReviewCts = null;
                if (_checkAllReviewsButton != null && IsInstanceValid(_checkAllReviewsButton))
                {
                    _checkAllReviewsButton.Disabled = false;
                    WorkshopUiTheme.SetButtonText(_checkAllReviewsButton, T("Check All Reviews"), isCompact: true);
                }
            }

            cts.Dispose();
        }
    }

    private async Task RefreshReviewStatusAsync(bool manualTrigger)
    {
        if (_selected == null)
            return;

        var mod = _selected;
        var modPath = mod.Path;
        var itemId = ResolveCurrentWorkshopItemId();

        CancelReviewCheck();
        var serial = ++_reviewCheckSerial;
        var cts = new CancellationTokenSource();
        _reviewCheckCts = cts;

        if (itemId is null or 0)
        {
            var unbound = WorkshopReviewCheckResult.NotBound();
            _reviewCache.Remove(modPath);
            ApplyReviewResultToUi(unbound);
            RebuildModList();
            return;
        }

        WorkshopReviewCheckResult? preCached = null;
        var hasCachedDisplay = !manualTrigger &&
                               _reviewCache.TryGetValue(modPath, out preCached) &&
                               preCached.ItemId == itemId.Value &&
                               preCached.QueryStatus == WorkshopReviewQueryStatus.Resolved;

        if (hasCachedDisplay && preCached != null)
        {
            ApplyReviewResultToUi(preCached);
        }
        else
        {
            _activeSingleReviewPath = modPath;
            _reviewCheckingPaths.Add(modPath);
            ApplyReviewCheckingState();
            RebuildModList();
        }

        if (manualTrigger)
            SetActivity(T("Checking Workshop review status..."));

        try
        {
            var result = await WorkshopReviewService.CheckAsync(
                mod,
                itemId.Value,
                forceRefresh: manualTrigger,
                approvedOnlyCache: false,
                cancellationToken: cts.Token);
            if (serial != _reviewCheckSerial || _selected == null ||
                !string.Equals(_selected.Path, modPath, StringComparison.OrdinalIgnoreCase))
                return;

            var previousBadge = hasCachedDisplay ? FormatReviewShortBadge(preCached!) : default;
            var nextBadge = FormatReviewShortBadge(result);
            _reviewCache[modPath] = result;
            ApplyReviewResultToUi(result);

            if (hasCachedDisplay && previousBadge != nextBadge && IsInstanceValid(this) && IsInstanceValid(_modList))
                RebuildModList();

            if (manualTrigger)
                SetActivity(string.Format(T("Review status: {0}"), nextBadge.Label), nextBadge.Tone);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer check or mod switch.
        }
        catch (Exception ex)
        {
            if (serial != _reviewCheckSerial)
                return;

            Main.Logger.Warn($"[ReviewStatus] Unexpected check error for {mod.Id}: {ex}");
            var failed = new WorkshopReviewCheckResult(
                WorkshopReviewQueryStatus.Unreachable,
                WorkshopReviewStatusParser.Unreadable,
                itemId,
                null,
                WorkshopReviewKeySource.None,
                null,
                false,
                DateTimeOffset.UtcNow);
            ApplyReviewResultToUi(failed);
        }
        finally
        {
            if (serial == _reviewCheckSerial && !hasCachedDisplay)
            {
                _reviewCheckingPaths.Remove(modPath);
                _activeSingleReviewPath = null;
                if (IsInstanceValid(this) && IsInstanceValid(_modList))
                    RebuildModList();
            }
        }
    }

    private void ApplyReviewCheckingState()
    {
        _headerReviewPill?.SetState(T("Review: Checking..."), WorkshopStatusTone.Neutral,
            T("Checking MegaCrit review status..."));
        _reviewCardPill?.SetState(T("Checking..."), WorkshopStatusTone.Neutral);
        if (_reviewHeadlineLabel != null && IsInstanceValid(_reviewHeadlineLabel))
            _reviewHeadlineLabel.Text = T("Checking review status...");
        if (_reviewDetailLabel != null && IsInstanceValid(_reviewDetailLabel))
        {
            _reviewDetailLabel.Text = T("Contacting MegaCrit Workshop review service...");
            _reviewDetailLabel.Visible = true;
        }

        if (_reviewRulesContainer != null && IsInstanceValid(_reviewRulesContainer))
        {
            Clear(_reviewRulesContainer);
            _reviewRulesContainer.Visible = false;
        }

        if (_reviewLocalDiffBanner != null && IsInstanceValid(_reviewLocalDiffBanner))
            _reviewLocalDiffBanner.Visible = false;
        if (_reviewBannerPanel != null && _reviewBannerBar != null && IsInstanceValid(_reviewBannerPanel))
            WorkshopUiTheme.ApplyAccentBannerTone(_reviewBannerPanel, _reviewBannerBar, WorkshopStatusTone.Neutral, 8, 5);
    }

    private void ApplyReviewResultToUi(WorkshopReviewCheckResult result)
    {
        var (shortText, tone) = FormatReviewShortBadge(result);
        var (headline, detail) = FormatReviewSummaryText(result);

        _headerReviewPill?.SetState(
            string.Format(T("Review: {0}"), shortText),
            tone,
            string.IsNullOrWhiteSpace(detail) ? headline : $"{headline}\n{detail}");
        _reviewCardPill?.SetState(shortText, tone);

        if (_reviewBannerPanel != null && _reviewBannerBar != null && IsInstanceValid(_reviewBannerPanel))
            WorkshopUiTheme.ApplyAccentBannerTone(_reviewBannerPanel, _reviewBannerBar, tone, 8, 5);

        if (_reviewHeadlineLabel != null && IsInstanceValid(_reviewHeadlineLabel))
        {
            _reviewHeadlineLabel.Text = headline;
            _reviewHeadlineLabel.AddThemeColorOverride("font_color",
                tone == WorkshopStatusTone.Neutral
                    ? RitsuShellTheme.Current.Text.LabelPrimary
                    : WorkshopUiTheme.ResolveStatusColor(RitsuShellTheme.Current, tone));
        }

        if (_reviewDetailLabel != null && IsInstanceValid(_reviewDetailLabel))
        {
            _reviewDetailLabel.Text = detail;
            _reviewDetailLabel.Visible = !string.IsNullOrWhiteSpace(detail);
        }

        if (_reviewRulesContainer != null && IsInstanceValid(_reviewRulesContainer))
        {
            Clear(_reviewRulesContainer);
            if (result.QueryStatus == WorkshopReviewQueryStatus.Resolved &&
                result.Answer.State == WorkshopReviewState.NotApproved &&
                result.Answer.Rules.Count > 0)
            {
                _reviewRulesContainer.Visible = true;
                var dangerColor = WorkshopUiTheme.ResolveStatusColor(RitsuShellTheme.Current, WorkshopStatusTone.Danger);
                foreach (var rule in result.Answer.Rules)
                {
                    var ruleLabel = WorkshopUiTheme.CreateBodyLabel($"• {FormatReviewRule(rule)}", true);
                    ruleLabel.AddThemeColorOverride("font_color", dangerColor);
                    _reviewRulesContainer.AddChild(ruleLabel);
                }
            }
            else
            {
                _reviewRulesContainer.Visible = false;
            }
        }

        if (_reviewLocalDiffBanner != null && _reviewLocalDiffBar != null && IsInstanceValid(_reviewLocalDiffBanner))
        {
            var showDiff = result.HasLocalContentChangesSinceUpload &&
                           result.QueryStatus is WorkshopReviewQueryStatus.Resolved or WorkshopReviewQueryStatus.Unreachable;
            _reviewLocalDiffBanner.Visible = showDiff;
            if (showDiff)
            {
                if (_reviewLocalDiffLabel != null && IsInstanceValid(_reviewLocalDiffLabel))
                    _reviewLocalDiffLabel.Text = FormatReviewLocalDiffText(result);
                WorkshopUiTheme.ApplyAccentBannerTone(_reviewLocalDiffBanner, _reviewLocalDiffBar,
                    WorkshopStatusTone.Warning, 8, 5);
            }
        }

        _lastDisplayedReviewContentKey = result.ContentKey;
        if (_reviewMetaLabel != null && IsInstanceValid(_reviewMetaLabel))
        {
            var metaLine = FormatReviewMetaLine(result);
            _reviewMetaLabel.Text = metaLine;
            _reviewMetaLabel.TooltipText = metaLine;
        }
        if (_reviewCopyKeyButton != null && IsInstanceValid(_reviewCopyKeyButton))
        {
            _reviewCopyKeyButton.Visible = !string.IsNullOrWhiteSpace(result.ContentKey);
            _reviewCopyKeyButton.TooltipText = string.IsNullOrWhiteSpace(result.ContentKey)
                ? T("Copy content key")
                : $"{T("Copy content key")}\n{result.ContentKey}";
        }
    }

    private (string Label, WorkshopStatusTone Tone) FormatReviewShortBadge(WorkshopReviewCheckResult result)
    {
        return result.QueryStatus switch
        {
            WorkshopReviewQueryStatus.NotBound => (T("Not bound"), WorkshopStatusTone.Neutral),
            WorkshopReviewQueryStatus.NoContent => (T("No content"), WorkshopStatusTone.Neutral),
            WorkshopReviewQueryStatus.SymlinkBlocked => (T("Symlink blocked"), WorkshopStatusTone.Warning),
            WorkshopReviewQueryStatus.InvalidServiceUrl => (T("Invalid URL"), WorkshopStatusTone.Warning),
            WorkshopReviewQueryStatus.Unreachable => (T("Unreachable"), WorkshopStatusTone.Warning),
            _ => result.Answer.State switch
            {
                WorkshopReviewState.Approved => (T("Approved"), WorkshopStatusTone.Positive),
                WorkshopReviewState.Waiting => (T("Waiting"), WorkshopStatusTone.Warning),
                WorkshopReviewState.NotApproved => result.Answer.Rules.Count > 0
                    ? (string.Format(T("Not approved ({0})"), result.Answer.Rules.Count), WorkshopStatusTone.Danger)
                    : (T("Not approved"), WorkshopStatusTone.Danger),
                WorkshopReviewState.NotSeen => (T("Not seen"), WorkshopStatusTone.Neutral),
                _ => (T("Unreadable"), WorkshopStatusTone.Warning)
            }
        };
    }

    private (string Headline, string Detail) FormatReviewSummaryText(WorkshopReviewCheckResult result)
    {
        return result.QueryStatus switch
        {
            WorkshopReviewQueryStatus.NotBound => (
                T("No Workshop item bound."),
                T("Bind an existing Workshop item or upload content to check its MegaCrit review status.")),
            WorkshopReviewQueryStatus.NoContent => (
                T("No uploadable content files were found."),
                T("Check your mod directory and exclude rules.")),
            WorkshopReviewQueryStatus.SymlinkBlocked => (
                T("Review status cannot be looked up because the content directory holds a symbolic link."),
                T("Remove symbolic links from uploadable content files, then try again.")),
            WorkshopReviewQueryStatus.InvalidServiceUrl => (
                T("Review service URL is invalid."),
                T("STS2_MOD_REVIEW_URL must be an https address.")),
            WorkshopReviewQueryStatus.Unreachable => (
                T("Could not reach the review service."),
                T("Your upload is not affected; try checking again later.")),
            _ => result.Answer.State switch
            {
                WorkshopReviewState.Approved => (
                    T("Approved."),
                    T("This upload passed MegaCrit review and can be downloaded by players.")),
                WorkshopReviewState.Waiting => (
                    T("Waiting to be checked."),
                    T("Uploads are checked by MegaCrit before players can download them.")),
                WorkshopReviewState.NotApproved when result.Answer.Rules.Count == 0 => (
                    T("Not approved."),
                    T("See the Workshop mod rules page for requirements.")),
                WorkshopReviewState.NotApproved => (
                    T("Not approved: one or more mod rules were violated."),
                    T("Review the broken rules below and open the mod rules page for full details.")),
                WorkshopReviewState.NotSeen => (
                    T("Not seen yet. Check again later."),
                    result.KeySource == WorkshopReviewKeySource.LocalContent
                        ? T("No previous upload hash is recorded here, so the check used your current local content files. If you already edited local files after uploading, they won't match the uploaded build on Workshop.")
                        : T("If you just uploaded a new build, wait a moment for the review service to pick it up.")),
                _ => (
                    T("Could not read the answer from the review service."),
                    T("The service returned an unexpected response."))
            }
        };
    }

    private static string FormatReviewRule(int ruleNumber)
    {
        var titleKey = WorkshopReviewStatusParser.TryGetRuleTitleKey(ruleNumber);
        return titleKey != null
            ? string.Format(T("Rule {0}: {1}"), ruleNumber, T(titleKey))
            : string.Format(T("Rule {0}"), ruleNumber);
    }

    private static string FormatReviewLocalDiffText(WorkshopReviewCheckResult result)
    {
        var checkedHash = ShortHash(result.ContentKey ?? "");
        var localHash = ShortHash(result.LocalContentKey ?? "");
        return result.KeySource switch
        {
            WorkshopReviewKeySource.LastUpload => string.Format(
                T("Showing review status for your last uploaded build ({0}). Local content ({1}) has unpublished changes; upload content to submit the latest files for review."),
                checkedHash,
                localHash),
            WorkshopReviewKeySource.InstalledWorkshopCopy => string.Format(
                T("Showing review status for your installed Workshop copy ({0}). Local content ({1}) differs; upload content to submit the latest files for review."),
                checkedHash,
                localHash),
            _ => T("Local content files have changed since the checked build. Upload content to submit the latest files for review.")
        };
    }

    private static string FormatModLoadState(LocalModInfo mod)
    {
        return mod.LoadState switch
        {
            "Loaded" => T("Loaded"),
            "Not loaded" or "None" => T("Not loaded"),
            "Disabled" => T("Disabled"),
            "Failed" => T("Failed"),
            "DisabledDuplicate" => T("Duplicate (disabled)"),
            "AddedAtRuntime" => T("Added at runtime"),
            _ => mod.LoadState
        };
    }

    private static WorkshopStatusTone ResolveModLoadStateTone(LocalModInfo mod)
    {
        if (mod.IsLoaded)
            return WorkshopStatusTone.Positive;

        return mod.LoadState switch
        {
            "Failed" => WorkshopStatusTone.Danger,
            "Disabled" or "DisabledDuplicate" => WorkshopStatusTone.Warning,
            _ => WorkshopStatusTone.Neutral
        };
    }

    private string FormatReviewMetaLine(WorkshopReviewCheckResult result)
    {
        var parts = new List<string>();
        if (result.KeySource != WorkshopReviewKeySource.None)
            parts.Add($"{T("Source")}: {FormatReviewKeySource(result.KeySource)}");

        if (result.Answer.Updated is { } updated)
            parts.Add(string.Format(T("Review updated: {0}"), updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));

        if (!string.IsNullOrWhiteSpace(result.ContentKey))
            parts.Add($"{T("Content key")}: {ShortHash(result.ContentKey)}");

        if (result.HasLocalContentChangesSinceUpload && !string.IsNullOrWhiteSpace(result.LocalContentKey))
            parts.Add($"{T("Local hash")}: {ShortHash(result.LocalContentKey)}");

        parts.Add(string.Format(T("Checked: {0}"), result.CheckedUtc.ToLocalTime().ToString("HH:mm:ss")));
        return string.Join("  ·  ", parts);
    }

    private static string FormatReviewKeySource(WorkshopReviewKeySource source)
    {
        return source switch
        {
            WorkshopReviewKeySource.LastUpload => T("Last uploaded build"),
            WorkshopReviewKeySource.LocalContent => T("Current local content files"),
            WorkshopReviewKeySource.InstalledWorkshopCopy => T("Installed Workshop copy"),
            _ => T("Unknown")
        };
    }

    private static string FormatLastUploaded(DateTimeOffset? lastUploadedUtc)
    {
        return lastUploadedUtc is { } timestamp
            ? string.Format(T("Last uploaded: {0}"), timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm"))
            : T("Not uploaded from this workspace yet");
    }

    private void SelectChangedUploadFields()
    {
        if (_selected == null)
            return;

        var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(_selected.Path)) ??
                    new WorkshopUploadState();
        var contentDiff = GetOrComputeContentDiff(_selected, metadata, state, forceRecompute: true);

        SetUpdateFieldEnabled("title", IsFieldChanged("title"), save: false);
        SetUpdateFieldEnabled("description", IsFieldChanged("description"), save: false);
        SetUpdateFieldEnabled("visibility", IsFieldChanged("visibility"), save: false);
        SetUpdateFieldEnabled("tags", IsFieldChanged("tags"), save: false);
        SetUpdateFieldEnabled("preview", IsFieldChanged("preview"), save: false);
        SetUpdateFieldEnabled("additionalPreviews", IsFieldChanged("additionalPreviews"), save: false);
        SetUpdateFieldEnabled("dependencies", IsFieldChanged("dependencies"), save: false);
        SetUpdateFieldEnabled("content", contentDiff.HasChanges || _forceContentUpload, save: false);
        SaveDraftMetadata();
    }

    private void SetAllUploadFields(bool enabled)
    {
        foreach (var key in new[]
                 {
                     "title", "description", "visibility", "tags", "preview",
                     "additionalPreviews", "dependencies", "content"
                 })
            SetUpdateFieldEnabled(key, enabled, save: false);

        SaveDraftMetadata();
    }

    private void SetUpdateFieldEnabled(string key, bool enabled, bool save = true)
    {
        _updateChecks[key] = enabled;
        if (key.Equals("title", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("description", StringComparison.OrdinalIgnoreCase))
            _updateChecks["localized"] = IsChecked("title") || IsChecked("description");

        if (_updateCheckSyncers.TryGetValue(key, out var syncers))
            foreach (var syncer in syncers)
                syncer(enabled);

        if (save)
            SaveDraftMetadata();
    }

    private void RegisterUpdateCheckSyncer(string key, Action<bool> syncer)
    {
        if (!_updateCheckSyncers.TryGetValue(key, out var list))
        {
            list = [];
            _updateCheckSyncers[key] = list;
        }

        list.Add(syncer);
    }

    private Control CreateFieldUpdateControls(string key)
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ShrinkEnd,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Pass,
            TooltipText = T("Include this section when uploading")
        };
        row.AddThemeConstantOverride("separation", 6);

        row.AddChild(CreateChangeBadge(key));

        var toggle = new ModSettingsToggleControl(IsChecked(key), value => SetUpdateFieldEnabled(key, value))
        {
            CustomMinimumSize = new Vector2(56f, 28f),
            SizeFlagsHorizontal = SizeFlags.ShrinkEnd,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = T("Include this section when uploading")
        };
        RegisterUpdateCheckSyncer(key, value =>
        {
            if (IsInstanceValid(toggle))
                toggle.SetValue(value);
        });
        row.AddChild(toggle);
        return row;
    }

    private string FormatScopeChipText(string key, string label, string? overrideStatus)
    {
        if (!string.IsNullOrWhiteSpace(overrideStatus))
            return $"{label} · {overrideStatus}";

        var (badge, _) = ResolveChangeBadge(key);
        return $"{label} · {badge}";
    }

    private bool IsFieldChanged(string key)
    {
        if (_detectedChanges == null)
            return false;

        if (key.Equals("title", StringComparison.OrdinalIgnoreCase))
            return _detectedChanges.Contains("title") ||
                   _detectedChanges.Any(k => k.StartsWith("localized:", StringComparison.OrdinalIgnoreCase) &&
                                             k.EndsWith(":title", StringComparison.OrdinalIgnoreCase));

        if (key.Equals("description", StringComparison.OrdinalIgnoreCase))
            return _detectedChanges.Contains("description") ||
                   _detectedChanges.Any(k => k.StartsWith("localized:", StringComparison.OrdinalIgnoreCase) &&
                                             k.EndsWith(":description", StringComparison.OrdinalIgnoreCase));

        return _detectedChanges.Contains(key);
    }
}
