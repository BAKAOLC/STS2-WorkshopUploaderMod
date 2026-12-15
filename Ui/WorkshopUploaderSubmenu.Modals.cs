using Godot;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Controls;
using STS2RitsuLib.Ui.Icons;
using STS2RitsuLib.Ui.Layout;
using STS2RitsuLib.Ui.Shell;
using STS2WorkshopUploader.Workshop;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopUploaderSubmenu
{
    private Vector2 ResolveModalContentWidth(float desiredWidth)
    {
        var viewportWidth = GetViewport()?.GetVisibleRect().Size.X ?? 1280f;
        var width = Mathf.Min(desiredWidth, Math.Max(360f, viewportWidth - 120f));
        return new Vector2(width, 0f);
    }

    private float ResolveModalScrollHeight(float desiredHeight)
    {
        var viewportHeight = GetViewport()?.GetVisibleRect().Size.Y ?? 720f;
        return Mathf.Min(desiredHeight, Math.Max(180f, viewportHeight - 280f));
    }

    private void OpenCustomModal(
        string title,
        string? body,
        float desiredWidth,
        Action<VBoxContainer, RitsuModalDialog> buildContent)
    {
        CloseActiveModal();
        _activeModal = RitsuModalHost.OpenCustom(
            this,
            new RitsuModalOptions
            {
                Title = title,
                Body = body,
                MinimumContentSize = ResolveModalContentWidth(desiredWidth),
                DismissOnEscape = true,
                DismissOnBackdropClick = true
            },
            (host, dialog) =>
            {
                buildContent(host, dialog);
            },
            () => _activeModal = null);
    }

    private void OpenBindModal()
    {
        if (_selected == null)
            return;

        OpenCustomModal(
            T("Bind Workshop Item"),
            T("Search your target Workshop item, then bind its id to this local mod record."),
            780f,
            (host, dialog) =>
            {
                var searchRow = new HBoxContainer
                {
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Alignment = BoxContainer.AlignmentMode.Center
                };
                searchRow.AddThemeConstantOverride("separation", 8);

                var searchEdit = WorkshopUiTheme.CreateLineEdit(_workshopId?.Text ?? "",
                    T("Workshop item id or search text"), 260f, 38f);
                var (resultsScroll, resultsList) = WorkshopUiTheme.CreateScrollableColumn(8);
                resultsScroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(340f));

                async Task RunSearchAsync()
                {
                    if (_selected == null || !IsInstanceValid(resultsList))
                        return;

                    Clear(resultsList);
                    resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("Searching Steam Workshop...")));

                    try
                    {
                        var query = searchEdit.Text.Trim();
                        List<WorkshopItemSummary> results = ulong.TryParse(query, out var id)
                            ? await SteamWorkshopLookup.GetItemsAsync([id])
                            : await SteamWorkshopLookup.SearchAsync(query);

                        if (!IsInstanceValid(resultsList))
                            return;

                        Clear(resultsList);
                        if (results.Count == 0)
                        {
                            resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No matching Workshop items.")));
                            return;
                        }

                        foreach (var result in results)
                        {
                            var (itemCard, itemBody) = WorkshopUiTheme.CreateInsetCard(10, 8);
                            var row = new HBoxContainer
                            {
                                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                                Alignment = BoxContainer.AlignmentMode.Center
                            };
                            row.AddThemeConstantOverride("separation", 8);

                            var textCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                            textCol.AddThemeConstantOverride("separation", 2);
                            var titleLabel = WorkshopUiTheme.CreateStrongLabel(result.Title, false, trimEllipsis: true);
                            titleLabel.TooltipText = result.Title;
                            textCol.AddChild(titleLabel);
                            var summaryLabel = WorkshopUiTheme.CreateHintLabel(result.Summary, false, trimEllipsis: true);
                            summaryLabel.TooltipText = result.Summary;
                            textCol.AddChild(summaryLabel);
                            row.AddChild(textCol);

                            row.AddChild(WorkshopUiTheme.CreateActionButton(
                                T("Bind"),
                                () =>
                                {
                                    dialog.Close();
                                    BindWorkshopItem(result.Id, result);
                                },
                                ModSettingsButtonTone.Accent,
                                84f,
                                34f));

                            row.AddChild(WorkshopUiTheme.CreateCompactButton(
                                T("Bind + Sync"),
                                () =>
                                {
                                    dialog.Close();
                                    BindWorkshopItem(result.Id, result);
                                    _ = ApplyRemoteInfoSafelyAsync(result);
                                },
                                0f,
                                34f));

                            itemBody.AddChild(row);
                            resultsList.AddChild(itemCard);
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(T("Workshop item search failed"), ex);
                        if (IsInstanceValid(resultsList))
                        {
                            Clear(resultsList);
                            resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(
                                $"{T("Workshop item search failed")}: {ex.Message}"));
                        }
                    }
                }

                searchEdit.TextSubmitted += submitted => { _ = RunSearchAsync(); };
                searchRow.AddChild(searchEdit);

                var searchButton = WorkshopUiTheme.CreateCompactButton(T("Search"), () => _ = RunSearchAsync(), 0f, 38f);
                var bindIdButton = WorkshopUiTheme.CreateActionButton(
                    T("Bind ID"),
                    () =>
                    {
                        if (_selected == null || !ulong.TryParse(searchEdit.Text.Trim(), out var id))
                            return;
                        dialog.Close();
                        BindWorkshopItem(id, null);
                    },
                    ModSettingsButtonTone.Accent,
                    96f,
                    38f);
                searchRow.AddChild(searchButton);
                searchRow.AddChild(bindIdButton);
                host.AddChild(searchRow);

                resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(
                    T("Enter a Workshop item ID or keywords to search.")));
                host.AddChild(resultsScroll);

                var footer = CreateModalFooter(
                    WorkshopUiTheme.CreateActionButton(T("Close"), dialog.Close, ModSettingsButtonTone.Normal, 100f,
                        36f));
                host.AddChild(footer);
                dialog.WireFocusOrder([searchEdit, searchButton, bindIdButton]);
                Callable.From(() =>
                {
                    if (IsInstanceValid(searchEdit) && searchEdit.IsVisibleInTree())
                        searchEdit.GrabFocus();
                }).CallDeferred();
            });
    }

    private void OpenLanguageModal()
    {
        if (_selected == null)
            return;

        OpenCustomModal(
            T("Text languages"),
            T("Manage localized titles and descriptions stored for this mod."),
            680f,
            (host, dialog) =>
            {
                var existingList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                existingList.AddThemeConstantOverride("separation", 6);
                var addPickerSlot = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };

                void RebuildModalLists()
                {
                    if (_selected == null || !IsInstanceValid(existingList) || !IsInstanceValid(addPickerSlot))
                        return;

                    Clear(existingList);
                    foreach (var language in GetMetadataLanguageChoices(_selected))
                    {
                        var (itemCard, itemBody) = WorkshopUiTheme.CreateInsetCard(10, 6);
                        var row = new HBoxContainer
                        {
                            SizeFlagsHorizontal = SizeFlags.ExpandFill,
                            Alignment = BoxContainer.AlignmentMode.Center
                        };
                        row.AddThemeConstantOverride("separation", 8);

                        var label = WorkshopUiTheme.CreateStrongLabel(language.Label, false, trimEllipsis: true);
                        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                        row.AddChild(label);

                        if (string.Equals(language.Value, _metadataLanguage, StringComparison.OrdinalIgnoreCase))
                            row.AddChild(WorkshopStatusPill.CreateCompact(T("Active"), WorkshopStatusTone.Info));

                        row.AddChild(WorkshopUiTheme.CreateActionButton(
                            T("Edit"),
                            () =>
                            {
                                SelectLanguage(language.Value);
                                dialog.Close();
                            },
                            ModSettingsButtonTone.Accent,
                            76f,
                            32f));

                        if (!string.Equals(language.Value, "english", StringComparison.OrdinalIgnoreCase))
                            row.AddChild(WorkshopUiTheme.CreateIconButton(
                                RitsuUiGlyph.Trash,
                                T("Remove"),
                                () =>
                                {
                                    RemoveTextLanguage(language.Value);
                                    RebuildModalLists();
                                },
                                ModSettingsButtonTone.Danger,
                                size: 32f,
                                iconSize: 14));

                        itemBody.AddChild(row);
                        existingList.AddChild(itemCard);
                    }

                    Clear(addPickerSlot);
                    var addable = GetAddableLanguageChoices(_selected)
                        .Where(static choice => !string.IsNullOrWhiteSpace(choice.Value))
                        .Select(choice => new RitsuSearchableChoiceOption(choice.Value, choice.Label, choice.Value))
                        .ToArray();

                    if (addable.Length == 0)
                    {
                        addPickerSlot.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No more languages")));
                        return;
                    }

                    var picker = new RitsuSearchableChoice(
                        T("Add Language"),
                        T("Search languages..."),
                        T("No matching languages."),
                        addable);
                    picker.SelectionChanged += selectedCode =>
                    {
                        if (string.IsNullOrWhiteSpace(selectedCode))
                            return;
                        AddTextLanguage(selectedCode);
                        RebuildModalLists();
                    };
                    addPickerSlot.AddChild(picker);
                }

                host.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Existing languages")));
                var (scroll, scrollBody) = WorkshopUiTheme.CreateScrollableColumn(8);
                scroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(240f));
                scrollBody.AddChild(existingList);
                host.AddChild(scroll);

                host.AddChild(WorkshopUiTheme.CreateDivider());
                host.AddChild(addPickerSlot);

                RebuildModalLists();

                host.AddChild(CreateModalFooter(
                    WorkshopUiTheme.CreateActionButton(T("Close"), dialog.Close, ModSettingsButtonTone.Normal, 100f,
                        36f)));
            });
    }

    private void OpenMarkdownConversionModal()
    {
        if (_selected == null)
            return;

        OpenCustomModal(
            T("Markdown conversion"),
            T("Configure how Markdown descriptions and changelogs are converted to Steam BBCode."),
            620f,
            (host, dialog) =>
            {
                host.AddChild(ModSettingsUiControlTheming.CreateCompactEditorField(
                    T("Markdown block spacing"),
                    WorkshopUiTheme.CreateDropdown(
                        [
                            (MarkdownConversionOptions.BlockSpacingCompact, T("Compact")),
                            (MarkdownConversionOptions.BlockSpacingBlankLine, T("Blank line between blocks"))
                        ],
                        _markdownBlockSpacing,
                        value =>
                        {
                            _markdownBlockSpacing = value;
                            SaveMarkdownConversionOptions();
                        })));

                host.AddChild(ModSettingsUiControlTheming.CreateCompactEditorField(
                    T("Markdown soft line breaks"),
                    WorkshopUiTheme.CreateDropdown(
                        [
                            (MarkdownConversionOptions.SoftBreakHard, T("Render as Steam line breaks")),
                            (MarkdownConversionOptions.SoftBreakSpace, T("Collapse to spaces"))
                        ],
                        _markdownSoftBreaks,
                        value =>
                        {
                            _markdownSoftBreaks = value;
                            SaveMarkdownConversionOptions();
                        })));

                host.AddChild(ModSettingsUiControlTheming.CreateCompactEditorField(
                    T("Markdown inline code"),
                    WorkshopUiTheme.CreateDropdown(
                        [
                            (MarkdownConversionOptions.InlineCodeNoparse, T("Use noparse")),
                            (MarkdownConversionOptions.InlineCodeCode, T("Use code"))
                        ],
                        _markdownInlineCode,
                        value =>
                        {
                            _markdownInlineCode = value;
                            SaveMarkdownConversionOptions();
                        })));

                host.AddChild(WorkshopUiTheme.CreateLabeledToggle(
                    T("Steam BBCode HTML bridge"),
                    _markdownSteamBbCodeHtmlBridge,
                    value =>
                    {
                        _markdownSteamBbCodeHtmlBridge = value;
                        SaveMarkdownConversionOptions();
                    }));

                host.AddChild(CreateModalFooter(
                    WorkshopUiTheme.CreateActionButton(T("Close"), dialog.Close, ModSettingsButtonTone.Accent, 100f,
                        36f)));
            });
    }

    private void OpenExcludeModal()
    {
        if (_selected == null)
            return;

        var workingPatterns = _excludePatterns.ToList();

        OpenCustomModal(
            T("Content exclude patterns"),
            T("Files or directories matching these patterns are omitted from uploaded content packages."),
            680f,
            (host, dialog) =>
            {
                var (scroll, rows) = WorkshopUiTheme.CreateScrollableColumn(6);
                scroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(300f));

                void RebuildRows()
                {
                    if (!IsInstanceValid(rows))
                        return;

                    Clear(rows);
                    if (workingPatterns.Count == 0)
                    {
                        rows.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No exclude patterns.")));
                        return;
                    }

                    for (var i = 0; i < workingPatterns.Count; i++)
                    {
                        var index = i;
                        var row = new HBoxContainer
                        {
                            SizeFlagsHorizontal = SizeFlags.ExpandFill,
                            Alignment = BoxContainer.AlignmentMode.Center
                        };
                        row.AddThemeConstantOverride("separation", 8);

                        var edit = WorkshopUiTheme.CreateLineEdit(workingPatterns[index], "*.pdb, docs/, ...", 220f, 36f);
                        edit.TextChanged += value => workingPatterns[index] = value;
                        row.AddChild(edit);

                        row.AddChild(WorkshopUiTheme.CreateIconButton(
                            RitsuUiGlyph.Trash,
                            T("Remove"),
                            () =>
                            {
                                workingPatterns.RemoveAt(index);
                                RebuildRows();
                            },
                            ModSettingsButtonTone.Danger,
                            size: 36f,
                            iconSize: 15));

                        rows.AddChild(row);
                    }
                }

                RebuildRows();
                host.AddChild(scroll);

                var addButton = WorkshopUiTheme.CreateCompactButton(
                    T("Add Pattern"),
                    () =>
                    {
                        workingPatterns.Add("");
                        RebuildRows();
                    },
                    0f,
                    36f);
                var cancelButton = WorkshopUiTheme.CreateActionButton(T("Cancel"), dialog.Close,
                    ModSettingsButtonTone.Normal, 96f, 36f);
                var applyButton = WorkshopUiTheme.CreateActionButton(
                    T("Apply"),
                    () =>
                    {
                        _excludePatterns.Clear();
                        _excludePatterns.AddRange(workingPatterns
                            .Select(static p => p.Trim())
                            .Where(static p => !string.IsNullOrWhiteSpace(p))
                            .Distinct(StringComparer.OrdinalIgnoreCase));
                        dialog.Close();
                        SaveMetadata();
                        if (_selected != null)
                            RebuildEditor(_selected);
                    },
                    ModSettingsButtonTone.Accent,
                    104f,
                    36f);

                var footer = new HBoxContainer
                {
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Alignment = BoxContainer.AlignmentMode.Center
                };
                footer.AddThemeConstantOverride("separation", 8);
                footer.AddChild(addButton);
                footer.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
                footer.AddChild(cancelButton);
                footer.AddChild(applyButton);
                host.AddChild(footer);
            });
    }

    private void OpenDependencyModal()
    {
        if (_selected == null)
            return;

        OpenCustomModal(
            T("Manage Dependencies"),
            T("Search Steam Workshop or enter an item ID to add required Workshop items."),
            780f,
            (host, dialog) =>
            {
                var searchRow = new HBoxContainer
                {
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Alignment = BoxContainer.AlignmentMode.Center
                };
                searchRow.AddThemeConstantOverride("separation", 8);

                var searchEdit = WorkshopUiTheme.CreateLineEdit("", T("Search text or Workshop item id"), 260f, 38f);
                var (currentScroll, currentList) = WorkshopUiTheme.CreateScrollableColumn(6);
                currentScroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(140f));
                var (resultsScroll, resultsList) = WorkshopUiTheme.CreateScrollableColumn(6);
                resultsScroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(200f));

                void RebuildCurrentList()
                {
                    if (_selected == null || !IsInstanceValid(currentList))
                        return;

                    Clear(currentList);
                    var metadata = WorkshopMetadataEditor.LoadOrCreate(_selected);
                    if (metadata.Dependencies.Count == 0)
                    {
                        currentList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No dependencies.")));
                        return;
                    }

                    foreach (var id in metadata.Dependencies)
                    {
                        var (card, body) = WorkshopUiTheme.CreateInsetCard(10, 6);
                        var row = new HBoxContainer
                        {
                            SizeFlagsHorizontal = SizeFlags.ExpandFill,
                            Alignment = BoxContainer.AlignmentMode.Center
                        };
                        row.AddThemeConstantOverride("separation", 8);
                        var depText = FormatDependency(id);
                        var label = WorkshopUiTheme.CreateStrongLabel(depText, false, trimEllipsis: true);
                        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                        label.TooltipText = depText;
                        row.AddChild(label);
                        row.AddChild(WorkshopUiTheme.CreateIconButton(
                            RitsuUiGlyph.Trash,
                            T("Remove"),
                            () =>
                            {
                                RemoveDependency(id);
                                RebuildCurrentList();
                            },
                            ModSettingsButtonTone.Danger,
                            size: 32f,
                            iconSize: 14));
                        body.AddChild(row);
                        currentList.AddChild(card);
                    }
                }

                async Task RunSearchAsync()
                {
                    if (_selected == null || !IsInstanceValid(resultsList))
                        return;

                    Clear(resultsList);
                    resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("Searching Steam Workshop...")));

                    try
                    {
                        var query = searchEdit.Text.Trim();
                        List<WorkshopItemSummary> results = ulong.TryParse(query, out var id)
                            ? await SteamWorkshopLookup.GetItemsAsync([id])
                            : await SteamWorkshopLookup.SearchAsync(query);

                        if (!IsInstanceValid(resultsList))
                            return;

                        Clear(resultsList);
                        if (results.Count == 0)
                        {
                            resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No matching Workshop items.")));
                            return;
                        }

                        foreach (var result in results)
                        {
                            _dependencyTitles[result.Id] = result;
                            var (card, body) = WorkshopUiTheme.CreateInsetCard(10, 6);
                            var row = new HBoxContainer
                            {
                                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                                Alignment = BoxContainer.AlignmentMode.Center
                            };
                            row.AddThemeConstantOverride("separation", 8);

                            var textCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                            textCol.AddThemeConstantOverride("separation", 2);
                            var depTitle = WorkshopUiTheme.CreateStrongLabel(result.Title, false, trimEllipsis: true);
                            depTitle.TooltipText = result.Title;
                            textCol.AddChild(depTitle);
                            textCol.AddChild(WorkshopUiTheme.CreateHintLabel($"#{result.Id}", false, trimEllipsis: true));
                            row.AddChild(textCol);

                            row.AddChild(WorkshopUiTheme.CreateActionButton(
                                T("Add"),
                                () =>
                                {
                                    AddDependency(result.Id, result);
                                    RebuildCurrentList();
                                },
                                ModSettingsButtonTone.Accent,
                                76f,
                                32f));
                            body.AddChild(row);
                            resultsList.AddChild(card);
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(T("Dependency search failed"), ex);
                        if (IsInstanceValid(resultsList))
                        {
                            Clear(resultsList);
                            resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(
                                $"{T("Dependency search failed")}: {ex.Message}"));
                        }
                    }
                }

                searchEdit.TextSubmitted += submitted => { _ = RunSearchAsync(); };
                searchRow.AddChild(searchEdit);

                var searchButton = WorkshopUiTheme.CreateCompactButton(T("Search"), () => _ = RunSearchAsync(), 0f, 38f);
                var addIdButton = WorkshopUiTheme.CreateActionButton(
                    T("Add ID"),
                    () =>
                    {
                        if (_selected == null || !ulong.TryParse(searchEdit.Text.Trim(), out var id))
                            return;
                        AddDependency(id, null);
                        RebuildCurrentList();
                    },
                    ModSettingsButtonTone.Accent,
                    90f,
                    38f);
                searchRow.AddChild(searchButton);
                searchRow.AddChild(addIdButton);
                host.AddChild(searchRow);

                host.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Current dependencies")));
                RebuildCurrentList();
                host.AddChild(currentScroll);

                host.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Search results")));
                resultsList.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("Search text or Workshop item id")));
                host.AddChild(resultsScroll);

                host.AddChild(CreateModalFooter(
                    WorkshopUiTheme.CreateActionButton(T("Close"), dialog.Close, ModSettingsButtonTone.Normal, 100f,
                        36f)));
                dialog.WireFocusOrder([searchEdit, searchButton, addIdButton]);
            });
    }

    private void ShowUploadConfirmModal(WorkshopUploadMode mode, WorkshopUploadPlan plan)
    {
        var title = mode == WorkshopUploadMode.Full ? T("Upload Content + Info") : T("Upload Info");
        var showReviewNotice = mode == WorkshopUploadMode.Full && plan.WillUploadContent;
        var sections = BuildUploadSummarySections(plan);

        OpenCustomModal(
            title,
            $"{T("Workshop item")}: {FormatWorkshopId(plan)}  ·  {T("Upload scope")}: {(mode == WorkshopUploadMode.Full ? T("Info and content package") : T("Info only"))}",
            640f,
            (host, dialog) =>
            {
                var estimatedRows = sections.Sum(static section => section.Items.Count + 1);
                var desiredScrollHeight = sections.Count == 0
                    ? 64f
                    : Math.Clamp(estimatedRows * 24f + sections.Count * 10f + 24f, 96f,
                        showReviewNotice ? 260f : 320f);

                var (scroll, body) = WorkshopUiTheme.CreateScrollableColumn(8);
                scroll.CustomMinimumSize = new Vector2(0f, ResolveModalScrollHeight(desiredScrollHeight));

                var (summaryCard, summaryBody) = WorkshopUiTheme.CreateInsetCard(12, 10);
                summaryBody.AddThemeConstantOverride("separation", 8);

                if (sections.Count == 0)
                {
                    summaryBody.AddChild(WorkshopUiTheme.CreateSecondaryLabel(T("No queued changes."), true));
                }
                else
                {
                    foreach (var (sectionTitle, items) in sections)
                    {
                        var sectionBox = new VBoxContainer
                        {
                            SizeFlagsHorizontal = SizeFlags.ExpandFill,
                            MouseFilter = MouseFilterEnum.Ignore
                        };
                        sectionBox.AddThemeConstantOverride("separation", 3);
                        sectionBox.AddChild(WorkshopUiTheme.CreateStrongLabel(sectionTitle));
                        foreach (var item in items)
                            sectionBox.AddChild(WorkshopUiTheme.CreateBodyLabel($"  • {item}", true));
                        summaryBody.AddChild(sectionBox);
                    }
                }

                body.AddChild(summaryCard);
                host.AddChild(scroll);

                if (showReviewNotice)
                {
                    var (noticeBanner, _, noticeBody) = WorkshopUiTheme.CreateAccentBanner(WorkshopStatusTone.Info, 10, 6);
                    noticeBody.AddChild(WorkshopUiTheme.CreateSecondaryLabel(
                        T("Uploaded content builds are checked by MegaCrit before players can download them. You can track the result in the Review Status panel after uploading."),
                        true));
                    noticeBody.AddChild(WorkshopUiTheme.CreateLinkButton(
                        WorkshopReviewStatusParser.RulesPageUrl,
                        OpenModRulesPage,
                        T("Open Mod Rules")));
                    host.AddChild(noticeBanner);
                }

                var cancelButton = WorkshopUiTheme.CreateActionButton(T("Cancel"), dialog.Close,
                    ModSettingsButtonTone.Normal, 104f, 34f);
                var confirmButton = WorkshopUiTheme.CreateActionButton(
                    T("Upload"),
                    () =>
                    {
                        dialog.Close();
                        _ = UploadAsync(mode);
                    },
                    ModSettingsButtonTone.Accent,
                    120f,
                    34f);

                host.AddChild(CreateModalFooter(cancelButton, confirmButton));
                dialog.WireFocusOrder([cancelButton, confirmButton]);
                Callable.From(() =>
                {
                    if (IsInstanceValid(confirmButton) && confirmButton.IsVisibleInTree())
                        confirmButton.GrabFocus();
                }).CallDeferred();
            });
    }

    private void ShowRequiredGameVersionConfirmationPopup(ulong? workshopItemId)
    {
        var body = T(
            "Steam may return a timeout after applying supported game versions. Please open the Workshop page and confirm the supported game version range was applied correctly.");
        if (workshopItemId is null or 0)
        {
            RitsuModalHost.ShowNotice(
                this,
                T("Confirm supported game versions"),
                body,
                dismissText: T("OK"));
            return;
        }

        RitsuModalHost.ShowConfirm(
            this,
            T("Confirm supported game versions"),
            body,
            () => OpenWorkshopPage(workshopItemId),
            confirmText: T("Open Workshop Page"),
            cancelText: T("Close"));
    }

    private static HBoxContainer CreateModalFooter(params Control[] buttons)
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.End
        };
        row.AddThemeConstantOverride("separation", 8);
        foreach (var button in buttons)
            row.AddChild(button);
        return row;
    }
}
