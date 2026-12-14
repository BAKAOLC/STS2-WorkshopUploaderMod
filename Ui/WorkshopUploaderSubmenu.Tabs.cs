using Godot;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Icons;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopUploaderSubmenu
{
    private Control BuildStoreListingTab(LocalModInfo mod, WorkshopMetadata metadata)
    {
        var page = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        page.AddThemeConstantOverride("separation", 8);

        // Card 1: Compact Language, Visibility & Title header card
        var (basicCard, basicBody) = WorkshopUiTheme.CreateCard(10, 8);
        basicBody.AddThemeConstantOverride("separation", 6);

        var topGrid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        topGrid.AddThemeConstantOverride("h_separation", 14);
        topGrid.AddThemeConstantOverride("v_separation", 4);

        // Left: Text Language
        var langCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        langCol.AddThemeConstantOverride("separation", 4);
        var langHeader = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        langHeader.AddThemeConstantOverride("separation", 6);
        langHeader.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Text language")));
        langHeader.AddChild(CreateChangeBadge("localized"));
        langHeader.AddChild(WorkshopUiTheme.CreateCompactButton(T("Manage Languages"), OpenLanguageModal, 0f, 26f));
        langCol.AddChild(langHeader);

        _metadataLanguageSelect = WorkshopUiTheme.CreateDropdown(GetMetadataLanguageChoices(mod), _metadataLanguage,
            language =>
            {
                if (_loadingMetadataLanguage)
                    return;
                CommitDraftTextIfDirty();
                SaveCurrentLanguageText();
                _metadataLanguage = language;
                LoadLanguageText();
                RefreshChangeBadge("title");
                RefreshChangeBadge("description");
            }, 200f, 32f);
        langCol.AddChild(_metadataLanguageSelect);
        topGrid.AddChild(langCol);

        // Right: Visibility
        var visCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        visCol.AddThemeConstantOverride("separation", 4);
        var visHeader = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        visHeader.AddThemeConstantOverride("separation", 6);
        visHeader.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Visibility")));
        visHeader.AddChild(CreateFieldUpdateControls("visibility"));
        visCol.AddChild(visHeader);

        _visibility = WorkshopUiTheme.CreateDropdown(
            [
                ("private", T("Private")),
                ("friends_only", T("Friends only")),
                ("unlisted", T("Unlisted")),
                ("public", T("Public"))
            ],
            _visibilityValue,
            value =>
            {
                _visibilityValue = value;
                SaveDraftAndRefreshChangedSlots("visibility");
            },
            160f,
            32f);
        visCol.AddChild(_visibility);
        topGrid.AddChild(visCol);
        basicBody.AddChild(topGrid);

        // Title full-width row
        var titleCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleCol.AddThemeConstantOverride("separation", 4);
        var titleHeader = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleHeader.AddThemeConstantOverride("separation", 6);
        titleHeader.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Title")));
        titleHeader.AddChild(CreateFieldUpdateControls("title"));
        titleCol.AddChild(titleHeader);

        _title = WorkshopUiTheme.CreateLineEdit(ReadText(WorkshopPaths.TitleFile(mod.Path), metadata.Title ?? mod.Name),
            T("Title"), 120f, 32f);
        TrackDraftChanges(_title, "title");
        titleCol.AddChild(_title);
        basicBody.AddChild(titleCol);
        page.AddChild(basicCard);

        // Card 2: Description (Markdown) — expands to fill remaining viewport height
        var (descCard, descBody) = WorkshopUiTheme.CreateCard(10, 8);
        descCard.SizeFlagsVertical = SizeFlags.ExpandFill;
        descBody.SizeFlagsVertical = SizeFlags.ExpandFill;
        descBody.AddThemeConstantOverride("separation", 5);

        var descHeader = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        descHeader.AddThemeConstantOverride("separation", 8);

        var descHeading = WorkshopUiTheme.CreateSectionHeading(T("Summary / Description (Markdown)"));
        descHeading.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        descHeader.AddChild(descHeading);

        _markdownSummaryLabel = WorkshopUiTheme.CreateHintLabel(
            $"{T("Markdown conversion")}: {FormatMarkdownConversionSummary()}",
            false,
            trimEllipsis: true);
        _markdownSummaryLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _markdownSummaryLabel.TooltipText = _markdownSummaryLabel.Text;
        descHeader.AddChild(_markdownSummaryLabel);

        descHeader.AddChild(WorkshopUiTheme.CreateCompactButton(T("Configure Markdown"), OpenMarkdownConversionModal, 0f,
            26f));
        descHeader.AddChild(CreateFieldUpdateControls("description"));
        descBody.AddChild(descHeader);

        _description = WorkshopUiTheme.CreateTextEdit(
            ReadText(WorkshopPaths.DescriptionMarkdownFile(mod.Path), ""),
            minHeight: 300f,
            fontSize: 15);
        TrackDraftChanges(_description, "description");
        descBody.AddChild(_description);
        page.AddChild(descCard);

        return page;
    }

    private Control BuildMediaAndTagsTab(LocalModInfo mod, WorkshopMetadata metadata)
    {
        var page = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        page.AddThemeConstantOverride("separation", 8);

        page.AddChild(BuildMainPreviewCard(mod));
        page.AddChild(BuildAdditionalPreviewsCard(metadata));
        page.AddChild(BuildTagsCard());

        return page;
    }

    private Control BuildMainPreviewCard(LocalModInfo mod)
    {
        var (card, body) = WorkshopUiTheme.CreateCard();

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Preview image")));
        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Import Preview"), ImportPreview, 0f, 28f));

        _optimizePreviewButton = WorkshopUiTheme.CreateCompactButton(
            T("Optimize (JPG)"),
            RequestOptimizeMainPreview,
            0f,
            28f);
        _optimizePreviewButton.TooltipText = T("Resize and compress the preview image to a JPG under 1 MB.");
        header.AddChild(_optimizePreviewButton);

        header.AddChild(CreateFieldUpdateControls("preview"));
        body.AddChild(header);

        var previewRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        previewRow.AddThemeConstantOverride("separation", 14);

        var (thumbFrame, thumbBody) = WorkshopUiTheme.CreateInsetCard(6, 6);
        thumbFrame.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _previewImage = CreatePreviewImage(mod);
        thumbBody.AddChild(_previewImage);
        previewRow.AddChild(thumbFrame);

        var infoCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        infoCol.AddThemeConstantOverride("separation", 6);
        var previewPath = WorkshopPaths.PreviewFile(mod.Path);
        _previewInfoLabel = WorkshopUiTheme.CreateStrongLabel("", true);
        _previewBadgesRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _previewBadgesRow.AddThemeConstantOverride("separation", 6);
        _previewPathLabel = WorkshopUiTheme.CreateHintLabel(previewPath, true);
        _previewPathLabel.TooltipText = previewPath;
        var guideLabel = WorkshopUiTheme.CreateSecondaryLabel(
            T("Main thumbnail on Steam Workshop (PNG, JPG, or animated GIF up to 1 MB). Original files are kept on import; use Optimize if you want to resize or compress to JPG."));
        infoCol.AddChild(_previewInfoLabel);
        infoCol.AddChild(_previewBadgesRow);
        infoCol.AddChild(_previewPathLabel);
        infoCol.AddChild(guideLabel);
        previewRow.AddChild(infoCol);

        RefreshPreviewMetadataUi(previewPath);

        body.AddChild(previewRow);
        return card;
    }

    private void RefreshPreviewMetadataUi(string path)
    {
        var exists = File.Exists(path);
        var info = exists ? WorkshopPreviewImageProcessor.InspectFile(path) : null;

        if (_previewInfoLabel != null && IsInstanceValid(_previewInfoLabel))
            _previewInfoLabel.Text = !exists
                ? T("Not set")
                : info != null
                    ? Path.GetFileName(path)
                    : FormatPreviewFileStats(path);

        if (_previewPathLabel != null && IsInstanceValid(_previewPathLabel))
        {
            _previewPathLabel.Text = path;
            _previewPathLabel.TooltipText = path;
        }

        if (_optimizePreviewButton != null && IsInstanceValid(_optimizePreviewButton))
            _optimizePreviewButton.Disabled = !exists;

        if (_previewBadgesRow == null || !IsInstanceValid(_previewBadgesRow))
            return;

        Clear(_previewBadgesRow);
        if (!exists)
        {
            _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(T("Not set"), WorkshopStatusTone.Neutral));
            return;
        }

        if (info == null)
        {
            var fileInfo = new FileInfo(path);
            _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(
                FormatBytes(fileInfo.Length),
                fileInfo.Length > WorkshopPreviewImageProcessor.MaxUploadBytes
                    ? WorkshopStatusTone.Danger
                    : WorkshopStatusTone.Warning));
            return;
        }

        var formatTone = info.Format == WorkshopPreviewImageFormat.Gif
            ? WorkshopStatusTone.Info
            : info.IsSteamSupportedFormat
                ? WorkshopStatusTone.Neutral
                : WorkshopStatusTone.Warning;
        _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(
            FormatPreviewFormatLabel(info.Format),
            formatTone));

        if (info.IsAnimated)
            _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(
                string.Format(T("Animated · {0} frames"), info.FrameCount),
                WorkshopStatusTone.Info));

        if (info.Width > 0 && info.Height > 0)
            _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(
                $"{info.Width}×{info.Height}",
                WorkshopStatusTone.Neutral));

        if (info.ExceedsSteamLimit)
        {
            var overLimitPill = WorkshopStatusPill.CreateCompact(
                string.Format(T("{0} (> 1 MB)"), FormatBytes(info.FileSizeBytes)),
                WorkshopStatusTone.Danger);
            overLimitPill.TooltipText = T("Exceeds Steam Workshop's 1 MB preview image limit.");
            _previewBadgesRow.AddChild(overLimitPill);
        }
        else
        {
            _previewBadgesRow.AddChild(WorkshopStatusPill.CreateCompact(
                FormatBytes(info.FileSizeBytes),
                WorkshopStatusTone.Positive));
        }

        if (info.HasExtensionMismatch)
        {
            var mismatchPill = WorkshopStatusPill.CreateCompact(
                T("Extension mismatch"),
                WorkshopStatusTone.Warning);
            mismatchPill.TooltipText = T("The file extension does not match the actual image format.");
            _previewBadgesRow.AddChild(mismatchPill);
        }
    }

    private Control BuildAdditionalPreviewsCard(WorkshopMetadata metadata)
    {
        var (card, body) = WorkshopUiTheme.CreateCard();

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Additional preview images")));
        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Add Image"), ImportAdditionalPreview, 0f, 28f));
        header.AddChild(CreateFieldUpdateControls("additionalPreviews"));
        body.AddChild(header);

        _additionalPreviewSummary = WorkshopUiTheme.CreateHintLabel(
            $"{FormatAdditionalPreviews(metadata)}  ·  {T("These images appear after the main Workshop preview image.")}");
        body.AddChild(_additionalPreviewSummary);

        _additionalPreviewRows = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _additionalPreviewRows.AddThemeConstantOverride("separation", 6);
        body.AddChild(_additionalPreviewRows);
        RebuildAdditionalPreviewRows(metadata);

        return card;
    }

    private void RebuildAdditionalPreviewRows(WorkshopMetadata metadata)
    {
        if (_selected == null || _additionalPreviewRows == null || !IsInstanceValid(_additionalPreviewRows))
            return;

        Clear(_additionalPreviewRows);
        var previews = metadata.AdditionalPreviewImages
            .Select(WorkshopPaths.NormalizeAdditionalPreviewFileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (_additionalPreviewSummary != null && IsInstanceValid(_additionalPreviewSummary))
            _additionalPreviewSummary.Text =
                $"{FormatAdditionalPreviews(metadata)}  ·  {T("These images appear after the main Workshop preview image.")}";

        if (previews.Count == 0)
        {
            _additionalPreviewRows.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No additional preview images.")));
            return;
        }

        for (var index = 0; index < previews.Count; index++)
        {
            var fileName = previews[index];
            var path = WorkshopPaths.AdditionalPreviewFile(_selected.Path, fileName);
            var (rowCard, rowBody) = WorkshopUiTheme.CreateInsetCard(8, 6);

            var row = new HBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddThemeConstantOverride("separation", 10);

            var image = new WorkshopPreviewTextureRect
            {
                CustomMinimumSize = new Vector2(128f, 72f),
                SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
            };
            if (File.Exists(path))
                image.LoadFromFile(path);
            else
                image.ClearPreview();
            row.AddChild(image);

            var info = image.CurrentImageInfo ?? (File.Exists(path) ? WorkshopPreviewImageProcessor.InspectFile(path) : null);

            var nameCol = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore
            };
            nameCol.AddThemeConstantOverride("separation", 2);
            var nameLabel = WorkshopUiTheme.CreateStrongLabel(fileName, false, trimEllipsis: true);
            nameLabel.TooltipText = fileName;
            nameCol.AddChild(nameLabel);

            var metaText = FormatAdditionalPreviewMeta(path, info);
            var metaLabel = WorkshopUiTheme.CreateHintLabel(metaText, false, trimEllipsis: true);
            metaLabel.TooltipText = metaText;
            nameCol.AddChild(metaLabel);
            row.AddChild(nameCol);

            if (info is { ExceedsSteamLimit: true })
            {
                var overLimitPill = WorkshopStatusPill.CreateCompact(T("> 1 MB"), WorkshopStatusTone.Danger);
                overLimitPill.TooltipText = T("Exceeds Steam Workshop's 1 MB preview image limit.");
                row.AddChild(overLimitPill);
            }

            if (info is { HasExtensionMismatch: true })
            {
                var mismatchPill = WorkshopStatusPill.CreateCompact(T("Extension mismatch"), WorkshopStatusTone.Warning);
                mismatchPill.TooltipText = T("The file extension does not match the actual image format.");
                row.AddChild(mismatchPill);
            }

            var optimize = WorkshopUiTheme.CreateCompactButton(
                T("Optimize"),
                () => RequestOptimizeAdditionalPreview(fileName),
                0f,
                28f);
            optimize.TooltipText = T("Resize and compress this preview image to a JPG under 1 MB.");
            optimize.Disabled = !File.Exists(path);
            row.AddChild(optimize);

            var up = WorkshopUiTheme.CreateIconButton(
                RitsuUiGlyph.ChevronUp,
                T("Up"),
                () => MoveAdditionalPreview(fileName, -1),
                size: 28f,
                iconSize: 14);
            up.Disabled = index == 0;

            var down = WorkshopUiTheme.CreateIconButton(
                RitsuUiGlyph.ChevronDown,
                T("Down"),
                () => MoveAdditionalPreview(fileName, 1),
                size: 28f,
                iconSize: 14);
            down.Disabled = index == previews.Count - 1;

            var remove = WorkshopUiTheme.CreateIconButton(
                RitsuUiGlyph.Trash,
                T("Remove"),
                () => RemoveAdditionalPreview(fileName),
                ModSettingsButtonTone.Danger,
                size: 28f,
                iconSize: 14);

            row.AddChild(up);
            row.AddChild(down);
            row.AddChild(remove);

            rowBody.AddChild(row);
            _additionalPreviewRows.AddChild(rowCard);
        }
    }

    private Control BuildTagsCard()
    {
        var (card, body) = WorkshopUiTheme.CreateCard();

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Tags")));

        _tagCountPill = WorkshopStatusPill.CreateCompact(
            string.Format(T("{0} selected"), _tagSelection.Count),
            _tagSelection.Count > 0 ? WorkshopStatusTone.Info : WorkshopStatusTone.Neutral);
        header.AddChild(_tagCountPill);

        header.AddChild(WorkshopUiTheme.CreateIconButton(
            RitsuUiGlyph.Refresh,
            T("Refresh from Workshop"),
            () => _ = RefreshTagsFromWorkshopAsync(),
            size: 28f,
            iconSize: 14));
        header.AddChild(CreateFieldUpdateControls("tags"));
        body.AddChild(header);

        _tagSourceStatus = WorkshopUiTheme.CreateHintLabel(FormatTagSourceStatus());
        body.AddChild(_tagSourceStatus);

        // Add custom tag inline row
        var customRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        customRow.AddThemeConstantOverride("separation", 6);
        var customInput = WorkshopUiTheme.CreateLineEdit("", T("Custom tag"), 180f, 30f);
        void SubmitCustomTag()
        {
            var value = customInput.Text.Trim();
            if (string.IsNullOrWhiteSpace(value))
                return;
            _tagSelection.Add(value);
            _tagOptions = MergeTagOptions(_tagOptions.Append(WorkshopTagCatalog.OptionFor(value)));
            customInput.Text = "";
            RebuildInlineTagGroups();
            SaveDraftAndRefreshChangedSlots("tags");
        }
        customInput.TextSubmitted += _ => SubmitCustomTag();
        customRow.AddChild(customInput);
        customRow.AddChild(WorkshopUiTheme.CreateCompactButton(T("Add Custom Tag"), SubmitCustomTag, 0f, 30f));
        body.AddChild(customRow);

        _tagsHostContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _tagsHostContainer.AddThemeConstantOverride("separation", 10);
        body.AddChild(_tagsHostContainer);

        RebuildInlineTagGroups();
        return card;
    }

    private void RebuildInlineTagGroups()
    {
        if (_tagsHostContainer == null || !IsInstanceValid(_tagsHostContainer))
            return;

        Clear(_tagsHostContainer);
        _tagOptions = MergeTagOptions(_tagOptions);

        if (_tagCountPill != null && IsInstanceValid(_tagCountPill))
            _tagCountPill.SetState(
                string.Format(T("{0} selected"), _tagSelection.Count),
                _tagSelection.Count > 0 ? WorkshopStatusTone.Info : WorkshopStatusTone.Neutral);
        if (_tagSourceStatus != null && IsInstanceValid(_tagSourceStatus))
            _tagSourceStatus.Text = FormatTagSourceStatus();

        // Official tags always expanded directly for 1-click ergonomics
        _tagsHostContainer.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Official tags")));
        _tagsHostContainer.AddChild(CreateTagChipGrid(WorkshopTagCatalog.PageObservedTags, 4));

        // Language tags inside RitsuLib's ModSettingsCollapsibleSection (collapsed by default)
        var languageSelectedCount = WorkshopTagCatalog.LanguageTags.Count(tag => _tagSelection.Contains(tag.Value));
        var languageSection = new ModSettingsCollapsibleSection(
            languageSelectedCount > 0
                ? $"{T("Language tags")} ({languageSelectedCount})"
                : T("Language tags"),
            "language_tags",
            null,
            startCollapsed: languageSelectedCount == 0,
            [CreateTagChipGrid(WorkshopTagCatalog.LanguageTags, 3)]);
        _tagsHostContainer.AddChild(languageSection);

        // Custom / observed tags inside ModSettingsCollapsibleSection
        var customSelectedCount = _tagOptions.Count(tag => _tagSelection.Contains(tag.Value));
        Control customContent = _tagOptions.Count == 0
            ? WorkshopUiTheme.CreateSecondaryLabel(T("No custom tags."))
            : CreateTagChipGrid(_tagOptions, 4);
        var customSection = new ModSettingsCollapsibleSection(
            customSelectedCount > 0
                ? $"{T("Custom tags")} ({customSelectedCount})"
                : T("Custom tags"),
            "custom_tags",
            null,
            startCollapsed: customSelectedCount == 0,
            [customContent]);
        _tagsHostContainer.AddChild(customSection);
    }

    private GridContainer CreateTagChipGrid(IReadOnlyList<WorkshopTagOption> tags, int columns)
    {
        var grid = new GridContainer
        {
            Columns = columns,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);

        foreach (var tag in tags)
        {
            var isSelected = _tagSelection.Contains(tag.Value);
            var chip = ModSettingsUiControlTheming.CreateSettingsToggleButton(tag.DisplayName, isSelected);
            chip.CustomMinimumSize = new Vector2(0f, 30f);
            chip.AddThemeFontSizeOverride("font_size", 13);
            chip.TooltipText = $"{T("Steam tag")}: {tag.Value} · {FormatTagSource(tag.Source)}";
            chip.Toggled += pressed =>
            {
                chip.AddThemeFontSizeOverride("font_size", 13);
                if (pressed)
                    _tagSelection.Add(tag.Value);
                else
                    _tagSelection.Remove(tag.Value);

                if (_tagCountPill != null && IsInstanceValid(_tagCountPill))
                    _tagCountPill.SetState(
                        string.Format(T("{0} selected"), _tagSelection.Count),
                        _tagSelection.Count > 0 ? WorkshopStatusTone.Info : WorkshopStatusTone.Neutral);
                SaveDraftAndRefreshChangedSlots("tags");
            };
            grid.AddChild(chip);
        }

        return grid;
    }

    private Control BuildPackageAndDepsTab(LocalModInfo mod, WorkshopMetadata metadata, WorkshopUploadState state)
    {
        var page = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        page.AddThemeConstantOverride("separation", 8);

        page.AddChild(BuildGameVersionsCard(metadata));
        page.AddChild(BuildContentPackageCard(mod, metadata, state));
        page.AddChild(BuildDependenciesCard(metadata));

        return page;
    }

    private Control BuildGameVersionsCard(WorkshopMetadata metadata)
    {
        var (card, body) = WorkshopUiTheme.CreateCard();
        body.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Supported game versions")));

        _gameBranches = WorkshopGameBranchCatalog.Load();
        _gameVersionMinSelection = ResolveBranchSelection(metadata.MinBranch);
        _gameVersionMaxSelection = ResolveBranchSelection(metadata.MaxBranch);
        var branchChoices = GetGameBranchChoices(metadata.MinBranch, metadata.MaxBranch);

        var grid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 6);

        grid.AddChild(ModSettingsUiControlTheming.CreateCompactEditorField(
            T("Earliest supported version"),
            WorkshopUiTheme.CreateDropdown(branchChoices, _gameVersionMinSelection, value =>
            {
                _gameVersionMinSelection = value;
                SaveDraftMetadata();
            })));

        grid.AddChild(ModSettingsUiControlTheming.CreateCompactEditorField(
            T("Latest supported version"),
            WorkshopUiTheme.CreateDropdown(branchChoices, _gameVersionMaxSelection, value =>
            {
                _gameVersionMaxSelection = value;
                SaveDraftMetadata();
            })));

        body.AddChild(grid);
        return card;
    }

    private Control BuildContentPackageCard(LocalModInfo mod, WorkshopMetadata metadata, WorkshopUploadState state)
    {
        var (card, body) = WorkshopUiTheme.CreateCard();

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Content Package")));
        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Manage Excludes"), OpenExcludeModal, 0f, 28f));
        header.AddChild(CreateFieldUpdateControls("content"));
        body.AddChild(header);

        var diff = GetOrComputeContentDiff(mod, metadata, state);
        var statsRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        statsRow.AddThemeConstantOverride("separation", 8);

        var filesSummary = WorkshopUiTheme.CreateSecondaryLabel(
            diff.Files.Count == 0 && diff.DeletedFiles.Length == 0
                ? T("No files will be uploaded.")
                : string.Format(T("{0} files, {1}"), diff.Files.Count,
                    FormatBytes(diff.Files.Sum(static file => file.Size))),
            false,
            trimEllipsis: true);
        filesSummary.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        statsRow.AddChild(filesSummary);

        if (diff.NewCount > 0)
            statsRow.AddChild(WorkshopStatusPill.CreateCompact($"{T("New")}: {diff.NewCount}",
                WorkshopStatusTone.Positive));
        if (diff.ModifiedCount > 0)
            statsRow.AddChild(WorkshopStatusPill.CreateCompact($"{T("Modified")}: {diff.ModifiedCount}",
                WorkshopStatusTone.Warning));
        if (diff.DeletedFiles.Length > 0)
            statsRow.AddChild(WorkshopStatusPill.CreateCompact($"{T("Deleted")}: {diff.DeletedFiles.Length}",
                WorkshopStatusTone.Danger));
        if (!diff.HasChanges && diff.Files.Count > 0)
            statsRow.AddChild(WorkshopStatusPill.CreateCompact(T("Unchanged"), WorkshopStatusTone.Positive));

        body.AddChild(statsRow);

        _excludeSummaryLabel = WorkshopUiTheme.CreateHintLabel(
            $"{T("Comparing with last uploaded record.")}  ·  {FormatExcludes()}");
        body.AddChild(_excludeSummaryLabel);

        var tree = new Tree
        {
            Columns = 4,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 310f)
        };
        WorkshopUiTheme.AttachTreeTheme(tree);
        tree.SetColumnTitle(0, T("Path"));
        tree.SetColumnTitle(1, T("Size"));
        tree.SetColumnTitle(2, T("Hash"));
        tree.SetColumnTitle(3, T("Status"));
        tree.SetColumnTitleAlignment(1, HorizontalAlignment.Right);
        tree.SetColumnTitleAlignment(2, HorizontalAlignment.Left);
        tree.SetColumnTitleAlignment(3, HorizontalAlignment.Left);
        tree.SetColumnExpand(0, true);
        tree.SetColumnExpand(1, false);
        tree.SetColumnExpand(2, false);
        tree.SetColumnExpand(3, false);
        tree.SetColumnCustomMinimumWidth(1, 100);
        tree.SetColumnCustomMinimumWidth(2, 115);
        tree.SetColumnCustomMinimumWidth(3, 100);

        var root = tree.CreateItem();
        var directories = new Dictionary<string, TreeItem>(StringComparer.OrdinalIgnoreCase) { [""] = root };

        foreach (var file in diff.Files)
        {
            var status = ResolveContentFileStatus(file, state.ContentFiles);
            AddContentTreeFile(tree, root, directories, file.Path, file.Size, file.Hash,
                FormatContentFileStatus(status), status);
        }

        foreach (var path in diff.DeletedFiles)
        {
            var old = state.ContentFiles[path];
            AddContentTreeFile(tree, root, directories, path, old.Size, old.Hash, T("Deleted"),
                ContentFileStatus.Deleted);
        }

        body.AddChild(tree);
        return card;
    }

    private Control BuildDependenciesCard(WorkshopMetadata metadata)
    {
        var (card, body) = WorkshopUiTheme.CreateCard();

        var header = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddThemeConstantOverride("separation", 8);
        header.AddChild(WorkshopUiTheme.CreateSectionHeading(T("Dependencies")));
        header.AddChild(WorkshopUiTheme.CreateCompactButton(T("Manage Dependencies"), OpenDependencyModal, 0f, 28f));
        header.AddChild(CreateFieldUpdateControls("dependencies"));
        body.AddChild(header);

        _dependencySummary = WorkshopUiTheme.CreateHintLabel(FormatDependenciesSummary(metadata));
        body.AddChild(_dependencySummary);

        _dependencyInlineList = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _dependencyInlineList.AddThemeConstantOverride("separation", 6);
        body.AddChild(_dependencyInlineList);
        RebuildInlineDependencyList(metadata);

        return card;
    }

    private void RebuildInlineDependencyList(WorkshopMetadata metadata)
    {
        if (_dependencySummary != null && IsInstanceValid(_dependencySummary))
            _dependencySummary.Text = FormatDependenciesSummary(metadata);

        if (_dependencyInlineList == null || !IsInstanceValid(_dependencyInlineList))
            return;

        Clear(_dependencyInlineList);
        if (metadata.Dependencies.Count == 0)
        {
            _dependencyInlineList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No dependencies.")));
            return;
        }

        foreach (var id in metadata.Dependencies)
        {
            var (rowCard, rowBody) = WorkshopUiTheme.CreateInsetCard(10, 6);
            var row = new HBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddThemeConstantOverride("separation", 8);

            var title = _dependencyTitles.TryGetValue(id, out var item) ? item.Title : id.ToString();
            var label = WorkshopUiTheme.CreateStrongLabel(title, false, trimEllipsis: true);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.TooltipText = title;
            row.AddChild(label);

            row.AddChild(WorkshopStatusPill.CreateCompact($"#{id}", WorkshopStatusTone.Neutral));
            row.AddChild(WorkshopUiTheme.CreateCompactButton(T("Open"), () => OpenWorkshopPage(id), 0f, 28f));
            row.AddChild(WorkshopUiTheme.CreateIconButton(
                RitsuUiGlyph.Trash,
                T("Remove"),
                () => RemoveDependency(id),
                ModSettingsButtonTone.Danger,
                size: 28f,
                iconSize: 13));

            rowBody.AddChild(row);
            _dependencyInlineList.AddChild(rowCard);
        }
    }

    private sealed record ContentDiffSummary(
        IReadOnlyList<ContentPackageFile> Files,
        string[] DeletedFiles,
        int NewCount,
        int ModifiedCount)
    {
        public bool HasChanges => NewCount > 0 || ModifiedCount > 0 || DeletedFiles.Length > 0;
    }

    private ContentDiffSummary GetOrComputeContentDiff(
        LocalModInfo mod,
        WorkshopMetadata metadata,
        WorkshopUploadState state,
        bool forceRecompute = false)
    {
        if (!forceRecompute && _cachedContentDiff != null &&
            _selected != null &&
            string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
            return _cachedContentDiff;

        var diff = ComputeContentDiffSummary(mod, metadata, state);
        if (_selected != null && string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase))
            _cachedContentDiff = diff;
        return diff;
    }

    private static ContentDiffSummary ComputeContentDiffSummary(
        LocalModInfo mod,
        WorkshopMetadata metadata,
        WorkshopUploadState state)
    {
        var files = StagingBuilder.EnumerateIncludedFiles(mod, metadata);
        var currentByPath = files.ToDictionary(static f => f.Path, StringComparer.OrdinalIgnoreCase);
        var deletedFiles = state.ContentFiles.Keys
            .Where(path => !currentByPath.ContainsKey(path))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var newCount = 0;
        var modifiedCount = 0;
        foreach (var file in files)
            switch (ResolveContentFileStatus(file, state.ContentFiles))
            {
                case ContentFileStatus.New:
                    newCount++;
                    break;
                case ContentFileStatus.Modified:
                    modifiedCount++;
                    break;
            }

        return new ContentDiffSummary(files, deletedFiles, newCount, modifiedCount);
    }

    private string FormatContentShortDiff(ContentDiffSummary diff)
    {
        var total = diff.NewCount + diff.ModifiedCount + diff.DeletedFiles.Length;
        return total > 0
            ? string.Format(T("{0} changed"), total)
            : T("Unchanged");
    }

    private static string FormatPreviewFileStats(string path)
    {
        if (!File.Exists(path))
            return T("Not set");

        var info = new FileInfo(path);
        return $"{info.Name} ({FormatBytes(info.Length)})";
    }

    private static string FormatPreviewFormatLabel(WorkshopPreviewImageFormat format)
    {
        return format switch
        {
            WorkshopPreviewImageFormat.Gif => "GIF",
            WorkshopPreviewImageFormat.Png => "PNG",
            WorkshopPreviewImageFormat.Jpeg => "JPG",
            WorkshopPreviewImageFormat.Webp => "WEBP",
            WorkshopPreviewImageFormat.Bmp => "BMP",
            WorkshopPreviewImageFormat.Tga => "TGA",
            _ => T("Unknown")
        };
    }

    private static string FormatAdditionalPreviewMeta(string path, WorkshopPreviewImageInfo? info)
    {
        if (!File.Exists(path))
            return T("Missing file");

        if (info == null)
            return FormatBytes(new FileInfo(path).Length);

        var parts = new List<string> { FormatPreviewFormatLabel(info.Format) };
        if (info.Width > 0 && info.Height > 0)
            parts.Add($"{info.Width}×{info.Height}");
        if (info.IsAnimated)
            parts.Add(string.Format(T("Animated · {0} frames"), info.FrameCount));
        parts.Add(FormatBytes(info.FileSizeBytes));
        return string.Join("  ·  ", parts);
    }
}
