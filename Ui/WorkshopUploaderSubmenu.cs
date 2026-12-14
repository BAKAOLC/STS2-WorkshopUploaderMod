using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;
using STS2RitsuLib.Search;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Icons;
using STS2RitsuLib.Ui.Layout;
using STS2RitsuLib.Ui.Shell;
using STS2RitsuLib.Ui.Shell.Theme;
using STS2WorkshopUploader.Workshop;
using HttpClient = System.Net.Http.HttpClient;

namespace STS2WorkshopUploader.Ui;

internal sealed partial class WorkshopUploaderSubmenu : NSubmenu
{
    private const int PreviewDownloadMaxAttempts = 3;
    private const double ToastDurationSeconds = 10d;

    private const string WorkshopLegalAgreementUrl =
        "https://steamcommunity.com/sharedfiles/workshoplegalagreement";

    private static readonly HttpClient PreviewHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly Dictionary<string, List<WorkshopStatusPill>> _changeBadges = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong, WorkshopItemSummary> _dependencyTitles = [];
    private readonly Dictionary<ulong, WorkshopEditPermission> _permissionCache = [];
    private readonly HashSet<string> _draftChangedSlots = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _excludePatterns = [];
    private readonly List<LocalModInfo> _mods = [];
    private readonly List<Button> _openWorkshopButtons = [];
    private readonly Dictionary<string, WorkshopReviewCheckResult> _reviewCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reviewCheckingPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tagSelection = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IDisposable> _tooltipLeases = [];
    private readonly Dictionary<string, bool> _updateChecks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Action<bool>>> _updateCheckSyncers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _scopeToggleChips = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Button Button, WorkshopUploadMode Mode)> _uploadButtons = [];

    private WorkshopUploadMode? _activeUploadMode;
    private int _activeTabIndex;
    private Label? _activityLabel;
    private VBoxContainer? _additionalPreviewRows;
    private Label? _additionalPreviewSummary;
    private bool _autoOpenWorkshopAfterUpload;
    private CancellationTokenSource? _batchReviewCts;
    private bool _canUploadBoundItem = true;
    private ContentDiffSummary? _cachedContentDiff;
    private ModSettingsMiniButton? _checkAllReviewsButton;
    private TextEdit? _changeNote;
    private VBoxContainer? _dependencyInlineList;
    private Label? _dependencySummary;
    private TextEdit? _description;
    private HashSet<string>? _detectedChanges;
    private bool _draftTextDirty;
    private Label? _excludeSummaryLabel;
    private bool _forceContentUpload;
    private IReadOnlyList<WorkshopGameBranchOption> _gameBranches = [];
    private string _gameVersionMaxSelection = "";
    private string _gameVersionMinSelection = "";
    private WorkshopStatusPill? _headerChangesPill;
    private WorkshopStatusPill? _headerPermissionPill;
    private WorkshopStatusPill? _headerReviewPill;
    private Label? _headerLastUploadLabel;
    private bool _loadingMetadataLanguage;
    private string _markdownBlockSpacing = MarkdownConversionOptions.BlockSpacingCompact;
    private string _markdownInlineCode = MarkdownConversionOptions.InlineCodeNoparse;
    private string _markdownSoftBreaks = MarkdownConversionOptions.SoftBreakHard;
    private bool _markdownSteamBbCodeHtmlBridge = true;
    private Label? _markdownSummaryLabel;
    private string _metadataLanguage = "english";
    private ModSettingsDropdownChoiceControl<string>? _metadataLanguageSelect;
    private VBoxContainer _modList = null!;
    private Label _modCountLabel = null!;
    private LineEdit _modSearchInput = null!;
    private MarginContainer _pageFrame = null!;
    private int _permissionCheckSerial;
    private string _permissionDetailText = "";
    private WorkshopPreviewTextureRect? _previewImage;
    private HBoxContainer? _previewBadgesRow;
    private Button? _optimizePreviewButton;
    private Label? _previewInfoLabel;
    private Label? _previewPathLabel;
    private bool _resizeLayoutRefreshQueued;
    private string? _activeSingleReviewPath;
    private CancellationTokenSource? _reviewCheckCts;
    private int _reviewCheckSerial;
    private PanelContainer? _reviewBannerPanel;
    private ColorRect? _reviewBannerBar;
    private Label? _reviewHeadlineLabel;
    private Label? _reviewDetailLabel;
    private VBoxContainer? _reviewRulesContainer;
    private PanelContainer? _reviewLocalDiffBanner;
    private ColorRect? _reviewLocalDiffBar;
    private Label? _reviewLocalDiffLabel;
    private Label? _reviewMetaLabel;
    private WorkshopStatusPill? _reviewCardPill;
    private RitsuIconButton? _reviewCopyKeyButton;
    private string? _lastDisplayedReviewContentKey;
    private LocalModInfo? _selected;
    private PanelContainer _sidebarPanel = null!;
    private Button[] _tabButtons = [];
    private Control[] _tabPages = [];
    private RitsuScrollContainer? _tabScroll;
    private VBoxContainer? _tagsHostContainer;
    private List<WorkshopTagOption> _tagOptions = [];
    private bool _tagRefreshStarted;
    private Label? _tagSourceStatus;
    private WorkshopStatusPill? _tagCountPill;
    private WorkshopTaskProgressOverlay _taskOverlay = null!;
    private LineEdit? _title;
    private Button? _unbindButton;
    private ModSettingsDropdownChoiceControl<string>? _visibility;
    private string _visibilityValue = "private";
    private LineEdit? _workshopId;
    private VBoxContainer _workspaceHost = null!;
    private RitsuModalDialog? _activeModal;

    protected override Control? InitialFocusedControl => null;

    public override void _Ready()
    {
        BuildShell();
        ConnectSignals();
        RitsuShellThemeBinding.Attach(this, OnShellThemeChanged, applyImmediately: true);
        EnsureTagsRefreshedInBackground();
        RefreshMods();
    }

    public override void _ExitTree()
    {
        CancelReviewCheck();
        CancelBatchReviewCheck();
        CloseActiveModal();
        DisposeTooltipLeases();
        _taskOverlay?.End();
        base._ExitTree();
    }

    public override void OnSubmenuClosed()
    {
        CommitDraftTextIfDirty();
        CancelReviewCheck();
        CancelBatchReviewCheck();
        CloseActiveModal();
        _taskOverlay?.End();
        base.OnSubmenuClosed();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
            QueueResizeLayoutRefresh();
    }

    private void OnShellThemeChanged(RitsuShellTheme _)
    {
        if (!IsInstanceValid(this))
            return;

        RitsuShellTooltipTheme.ApplyToTreeRoot(this);
        if (_selected != null && _reviewCache.TryGetValue(_selected.Path, out var cachedReview))
            ApplyReviewResultToUi(cachedReview);
    }

    private void BuildShell()
    {
        Name = "WorkshopUploaderSubmenu";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _pageFrame = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        _pageFrame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_pageFrame);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        root.AddThemeConstantOverride("separation", 6);
        _pageFrame.AddChild(root);

        root.AddChild(BuildTopBar());

        var body = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        body.AddThemeConstantOverride("separation", 10);
        root.AddChild(body);

        body.AddChild(BuildSidebarPane());
        body.AddChild(BuildWorkspacePane());

        var backButton = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("ui/back_button"))
            .Instantiate<NBackButton>();
        backButton.Name = "BackButton";
        AddChild(backButton);

        _taskOverlay = new WorkshopTaskProgressOverlay(T("Close"));
        AddChild(_taskOverlay);

        ApplyResponsiveShellLayout();
    }

    private Control BuildTopBar()
    {
        var bar = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        bar.AddThemeConstantOverride("separation", 8);

        var title = WorkshopUiTheme.CreateTitleLabel(T("Workshop Uploader"), 22);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        bar.AddChild(title);

        _checkAllReviewsButton = WorkshopUiTheme.CreateCompactButton(
            T("Check All Reviews"),
            () => _ = CheckAllReviewStatusesAsync(),
            0f,
            30f);
        _checkAllReviewsButton.TooltipText = T("Check review status for all bound local mods");
        bar.AddChild(_checkAllReviewsButton);

        var rulesButton = WorkshopUiTheme.CreateCompactButton(T("Mod Rules"), OpenModRulesPage, 0f, 30f);
        rulesButton.TooltipText = WorkshopReviewStatusParser.RulesPageUrl;
        bar.AddChild(rulesButton);

        var refreshModsButton = WorkshopUiTheme.CreateIconButton(
            RitsuUiGlyph.Refresh,
            T("Rescan local mods"),
            () =>
            {
                CommitDraftTextIfDirty();
                _permissionCache.Clear();
                RefreshMods();
                SetActivity(T("Local mod list refreshed."));
            },
            size: 30f,
            iconSize: 14);
        bar.AddChild(refreshModsButton);

        return bar;
    }

    private Control BuildSidebarPane()
    {
        _sidebarPanel = WorkshopUiTheme.CreateFramedPane(true);
        _sidebarPanel.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _sidebarPanel.SizeFlagsVertical = SizeFlags.ExpandFill;

        var sidebarRoot = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        sidebarRoot.AddThemeConstantOverride("separation", 6);

        var headerRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        headerRow.AddThemeConstantOverride("separation", 6);
        headerRow.AddChild(WorkshopUiTheme.CreateStrongLabel(T("Local Mods")));
        _modCountLabel = WorkshopUiTheme.CreateHintLabel("", false);
        _modCountLabel.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _modCountLabel.HorizontalAlignment = HorizontalAlignment.Right;
        headerRow.AddChild(_modCountLabel);
        sidebarRoot.AddChild(headerRow);

        _modSearchInput = WorkshopUiTheme.CreateLineEdit("", T("Search local mods..."), 160f, 30f);
        _modSearchInput.ClearButtonEnabled = true;
        _modSearchInput.TextChanged += _ => RebuildModList();
        sidebarRoot.AddChild(_modSearchInput);

        sidebarRoot.AddChild(WorkshopUiTheme.CreateDivider());

        var (sidebarScroll, modList) = WorkshopUiTheme.CreateScrollableColumn(5);
        _modList = modList;
        sidebarRoot.AddChild(sidebarScroll);

        _sidebarPanel.AddChild(WorkshopUiTheme.WrapWithMargin(sidebarRoot, 8));
        return _sidebarPanel;
    }

    private Control BuildWorkspacePane()
    {
        var workspacePanel = WorkshopUiTheme.CreateFramedPane(false);
        _workspaceHost = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _workspaceHost.AddThemeConstantOverride("separation", 6);
        workspacePanel.AddChild(WorkshopUiTheme.WrapWithMargin(_workspaceHost, 10, 8, 10, 8));
        return workspacePanel;
    }

    private void ApplyResponsiveShellLayout()
    {
        if (!IsInstanceValid(_pageFrame) || !IsInstanceValid(_sidebarPanel))
            return;

        var viewport = GetViewportRect().Size;
        var leftMargin = (int)Mathf.Clamp(viewport.X * 0.088f, 148f, 172f);
        var rightMargin = (int)Mathf.Clamp(viewport.X * 0.028f, 24f, 52f);
        var topMargin = (int)Mathf.Clamp(viewport.Y * 0.024f, 18f, 28f);
        var bottomMargin = (int)Mathf.Clamp(viewport.Y * 0.022f, 16f, 24f);
        _pageFrame.AddThemeConstantOverride("margin_left", leftMargin);
        _pageFrame.AddThemeConstantOverride("margin_right", rightMargin);
        _pageFrame.AddThemeConstantOverride("margin_top", topMargin);
        _pageFrame.AddThemeConstantOverride("margin_bottom", bottomMargin);
        _sidebarPanel.CustomMinimumSize = new Vector2(Mathf.Clamp(viewport.X * 0.185f, 236f, 296f), 0f);
    }

    private void QueueResizeLayoutRefresh()
    {
        if (!IsInsideTree())
            return;

        ApplyResponsiveShellLayout();
        if (_resizeLayoutRefreshQueued)
            return;

        _resizeLayoutRefreshQueued = true;
        Callable.From(() =>
        {
            _resizeLayoutRefreshQueued = false;
            if (IsInstanceValid(this) && IsInsideTree())
                ApplyResponsiveShellLayout();
        }).CallDeferred();
    }

    private void RefreshMods()
    {
        CancelBatchReviewCheck();
        _mods.Clear();
        _mods.AddRange(LocalModScanner.Scan(WorkshopPaths.ResolveDefaultModsRoot()));
        SeedPersistedReviewCache();
        RebuildModList();

        if (_mods.Count == 0)
        {
            ShowEmptyState(T("No local mods were found in the game's mods directory."), null);
            return;
        }

        if (_selected == null)
        {
            ShowEmptyState(
                T("Select a local mod"),
                T("Choose a mod from the list to inspect its review status and edit its Workshop listing."));
            return;
        }

        var selected = _mods.FirstOrDefault(m => string.Equals(m.Path, _selected.Path, StringComparison.OrdinalIgnoreCase));
        if (selected == null)
            ShowEmptyState(
                T("Select a local mod"),
                T("Choose a mod from the list to inspect its review status and edit its Workshop listing."));
        else
            SelectMod(selected);
    }

    private void SeedPersistedReviewCache()
    {
        foreach (var mod in _mods)
        {
            if (_reviewCache.ContainsKey(mod.Path))
                continue;

            var boundId = ReadStoredWorkshopId(mod.Path);
            if (boundId is null or 0)
                continue;

            var persisted = WorkshopReviewService.TryReadPersistedSnapshot(mod.Path, boundId.Value);
            if (persisted != null)
                _reviewCache[mod.Path] = persisted;
        }
    }

    private void RebuildModList()
    {
        DisposeTooltipLeases();
        Clear(_modList);

        var query = _modSearchInput?.Text.Trim() ?? string.Empty;
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var matched = _mods.Where(mod => MatchesModSearch(mod, terms)).ToList();
        _modCountLabel.Text = terms.Length == 0
            ? string.Format(T("{0} mods"), _mods.Count)
            : $"{matched.Count} / {_mods.Count}";

        if (matched.Count == 0)
        {
            var empty = WorkshopUiTheme.CreateSecondaryLabel(T("No matching local mods."));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            _modList.AddChild(WorkshopUiTheme.WrapWithMargin(empty, 8, 16, 8, 16));
            return;
        }

        foreach (var mod in matched)
            _modList.AddChild(CreateModListItem(mod));
    }

    private bool MatchesModSearch(LocalModInfo mod, string[] terms)
    {
        if (terms.Length == 0)
            return true;

        var boundId = ReadStoredWorkshopId(mod.Path)?.ToString() ?? string.Empty;
        var prepared = RitsuSearch.Prepare($"{mod.Name} {mod.Id} {boundId}");
        return terms.All(prepared.Contains);
    }

    private Control CreateModListItem(LocalModInfo mod)
    {
        var selected = _selected != null &&
                       string.Equals(_selected.Path, mod.Path, StringComparison.OrdinalIgnoreCase);
        var boundId = ReadStoredWorkshopId(mod.Path);
        _reviewCache.TryGetValue(mod.Path, out var cachedReview);

        var card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop
        };

        var hovered = false;
        void RefreshCardStyle(RitsuShellTheme theme)
        {
            if (!IsInstanceValid(card))
                return;

            var style = (StyleBoxFlat)RitsuShellPanelStyles.CreateSidebarModCardCompact(
                theme.Metric.Radius.Default,
                selected,
                0).Duplicate();
            if (hovered)
            {
                style.BorderColor = theme.Text.HoverHighlight;
                style.ShadowColor = new Color(
                    style.BorderColor.R,
                    style.BorderColor.G,
                    style.BorderColor.B,
                    selected ? 0.36f : 0.22f);
                style.ShadowSize = selected ? 5 : 3;
            }

            card.AddThemeStyleboxOverride("panel", style);
        }

        RitsuShellThemeBinding.Attach(card, RefreshCardStyle, applyImmediately: true);

        var hit = new ModSettingsGamepadCompatibleButton
        {
            Flat = true,
            Text = "",
            FocusMode = FocusModeEnum.All,
            MouseFilter = MouseFilterEnum.Stop,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        hit.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        hit.Pressed += () => SelectMod(mod);
        hit.MouseEntered += () =>
        {
            hovered = true;
            RefreshCardStyle(RitsuShellTheme.Current);
        };
        hit.MouseExited += () =>
        {
            hovered = false;
            RefreshCardStyle(RitsuShellTheme.Current);
        };
        hit.FocusEntered += () =>
        {
            hovered = true;
            RefreshCardStyle(RitsuShellTheme.Current);
        };
        hit.FocusExited += () =>
        {
            hovered = false;
            RefreshCardStyle(RitsuShellTheme.Current);
        };
        hit.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        hit.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
        hit.AddThemeStyleboxOverride("pressed", new StyleBoxEmpty());
        hit.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        card.AddChild(hit);

        var content = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        content.AddThemeConstantOverride("separation", 2);

        var title = WorkshopUiTheme.CreateStrongLabel(mod.Name, false, trimEllipsis: true);
        RitsuShellThemeBinding.Attach(title, theme =>
        {
            title.AddThemeFontSizeOverride("font_size", 14);
            title.AddThemeColorOverride("font_color", selected ? theme.Text.HoverHighlight : theme.Text.RichTitle);
        }, applyImmediately: true);
        content.AddChild(title);

        var idLabel = WorkshopUiTheme.CreateHintLabel(mod.Id, false, trimEllipsis: true);
        content.AddChild(idLabel);

        var badgeRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        badgeRow.AddThemeConstantOverride("separation", 4);

        if (!boundId.HasValue)
        {
            badgeRow.AddChild(WorkshopStatusPill.CreateCompact(T("Unbound"), WorkshopStatusTone.Neutral));
        }
        else
        {
            badgeRow.AddChild(WorkshopStatusPill.CreateCompact($"#{boundId.Value}", WorkshopStatusTone.Info));

            if (_reviewCheckingPaths.Contains(mod.Path))
            {
                badgeRow.AddChild(WorkshopStatusPill.CreateCompact(T("Checking..."), WorkshopStatusTone.Info));
            }
            else if (cachedReview != null && cachedReview.QueryStatus != WorkshopReviewQueryStatus.NotBound)
            {
                var (reviewShort, reviewTone) = FormatReviewShortBadge(cachedReview);
                badgeRow.AddChild(WorkshopStatusPill.CreateCompact(reviewShort, reviewTone));
            }
            else
            {
                badgeRow.AddChild(WorkshopStatusPill.CreateCompact(T("Unchecked"), WorkshopStatusTone.Neutral));
            }
        }

        content.AddChild(badgeRow);
        card.AddChild(WorkshopUiTheme.WrapWithMargin(content, 8, 6, 8, 6));

        _tooltipLeases.Add(RitsuTooltipService.Attach(hit, () => BuildModCardTooltip(mod, boundId)));
        return card;
    }

    private RitsuTooltipContent BuildModCardTooltip(
        LocalModInfo mod,
        ulong? boundId)
    {
        var theme = RitsuShellTheme.Current;
        _reviewCache.TryGetValue(mod.Path, out var review);
        var loadTone = ResolveModLoadStateTone(mod);

        var rows = new List<RitsuTooltipRow>
        {
            new(T("Status"), FormatModLoadState(mod), WorkshopUiTheme.ResolveStatusColor(theme, loadTone)),
            new(T("Workshop ID"),
                boundId.HasValue ? $"#{boundId.Value}" : T("Not bound"),
                WorkshopUiTheme.ResolveStatusColor(theme,
                    boundId.HasValue ? WorkshopStatusTone.Info : WorkshopStatusTone.Neutral))
        };

        var accentTone = boundId.HasValue ? WorkshopStatusTone.Info : WorkshopStatusTone.Neutral;
        string? body = null;

        if (boundId.HasValue)
        {
            if (_reviewCheckingPaths.Contains(mod.Path))
            {
                accentTone = WorkshopStatusTone.Info;
                rows.Add(new RitsuTooltipRow(
                    T("Review status"),
                    T("Checking..."),
                    WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Info)));
            }
            else if (review != null && review.QueryStatus != WorkshopReviewQueryStatus.NotBound)
            {
                var (label, tone) = FormatReviewShortBadge(review);
                accentTone = tone == WorkshopStatusTone.Neutral ? WorkshopStatusTone.Info : tone;
                rows.Add(new RitsuTooltipRow(
                    T("Review status"),
                    label,
                    WorkshopUiTheme.ResolveStatusColor(theme, tone)));

                if (review.QueryStatus == WorkshopReviewQueryStatus.Resolved &&
                    review.Answer.State == WorkshopReviewState.NotApproved)
                    body = FormatReviewSummaryText(review).Headline;
            }
            else
            {
                rows.Add(new RitsuTooltipRow(
                    T("Review status"),
                    T("Unchecked"),
                    WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Neutral)));
            }
        }

        rows.Add(new RitsuTooltipRow(
            T("Path"),
            FormatCompactModPath(mod.Path),
            theme.Text.LabelSecondary));

        return new RitsuTooltipContent(
            mod.Name,
            Body: body,
            Subtitle: mod.Id,
            AccentColor: WorkshopUiTheme.ResolveStatusColor(theme, accentTone),
            Rows: rows);
    }

    private static string FormatCompactModPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return string.Empty;

        var compact = fullPath;
        try
        {
            var modsRoot = WorkshopPaths.ResolveDefaultModsRoot();
            if (!string.IsNullOrWhiteSpace(modsRoot))
            {
                var relative = Path.GetRelativePath(modsRoot, fullPath);
                if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
                    compact = Path.Combine("mods", relative);
            }
        }
        catch
        {
            // Fall back to tail segments below.
        }

        if (compact == fullPath)
        {
            var parts = fullPath
                .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries);
            compact = parts.Length >= 2
                ? $"…{Path.DirectorySeparatorChar}{parts[^2]}{Path.DirectorySeparatorChar}{parts[^1]}"
                : parts.Length == 1
                    ? parts[0]
                    : fullPath;
        }

        const int maxLength = 34;
        return compact.Length <= maxLength
            ? compact
            : $"…{compact[^(maxLength - 1)..]}";
    }

    private static ulong? ReadStoredWorkshopId(string modPath)
    {
        try
        {
            var metadata = WorkshopJson.Read<WorkshopMetadata>(WorkshopPaths.MetadataFile(modPath));
            if (metadata?.WorkshopItemId is > 0)
                return metadata.WorkshopItemId;
            var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(modPath));
            return state?.WorkshopItemId is > 0 ? state.WorkshopItemId : null;
        }
        catch
        {
            return null;
        }
    }

    private void SelectMod(LocalModInfo mod)
    {
        CommitDraftTextIfDirty();
        CancelReviewCheck();
        _selected = mod;
        RebuildModList();
        WorkshopTemplateService.EnsureTemplate(mod);
        RebuildEditor(mod);
    }

    private void ShowEmptyState(string title, string? description)
    {
        _selected = null;
        ResetEditorReferences();
        Clear(_workspaceHost);

        var center = new CenterContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        var (card, body) = WorkshopUiTheme.CreateInsetCard(24, 20);
        card.CustomMinimumSize = new Vector2(460f, 0f);
        var heading = WorkshopUiTheme.CreateTitleLabel(title, 22, true);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        body.AddChild(heading);

        if (!string.IsNullOrWhiteSpace(description))
        {
            var sub = WorkshopUiTheme.CreateSecondaryLabel(description);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            body.AddChild(sub);
        }

        center.AddChild(card);
        _workspaceHost.AddChild(center);
    }

    private void ResetEditorReferences()
    {
        _openWorkshopButtons.Clear();
        _uploadButtons.Clear();
        _changeBadges.Clear();
        _updateChecks.Clear();
        _updateCheckSyncers.Clear();
        _scopeToggleChips.Clear();
        _cachedContentDiff = null;
        _workshopId = null;
        _title = null;
        _description = null;
        _changeNote = null;
        _visibility = null;
        _metadataLanguageSelect = null;
        _previewImage = null;
        _previewBadgesRow = null;
        _optimizePreviewButton = null;
        _previewInfoLabel = null;
        _previewPathLabel = null;
        _additionalPreviewSummary = null;
        _additionalPreviewRows = null;
        _tagsHostContainer = null;
        _tagSourceStatus = null;
        _tagCountPill = null;
        _excludeSummaryLabel = null;
        _dependencySummary = null;
        _dependencyInlineList = null;
        _markdownSummaryLabel = null;
        _activityLabel = null;
        _unbindButton = null;
        _headerReviewPill = null;
        _headerPermissionPill = null;
        _headerChangesPill = null;
        _headerLastUploadLabel = null;
        _reviewBannerPanel = null;
        _reviewBannerBar = null;
        _reviewHeadlineLabel = null;
        _reviewDetailLabel = null;
        _reviewRulesContainer = null;
        _reviewLocalDiffBanner = null;
        _reviewLocalDiffBar = null;
        _reviewLocalDiffLabel = null;
        _reviewMetaLabel = null;
        _reviewCardPill = null;
        _reviewCopyKeyButton = null;
        _lastDisplayedReviewContentKey = null;
        _tabButtons = [];
        _tabPages = [];
        _tabScroll = null;
    }

    private void RebuildEditor(LocalModInfo mod)
    {
        ResetEditorReferences();
        Clear(_workspaceHost);

        var metadata = WorkshopMetadataEditor.LoadOrCreate(mod);
        var state = WorkshopJson.Read<WorkshopUploadState>(WorkshopPaths.StateFile(mod.Path)) ??
                    new WorkshopUploadState();
        ApplyMarkdownConversion(metadata.MarkdownConversion);
        _detectedChanges = TryDetectMetadataChanges(mod);
        _cachedContentDiff = ComputeContentDiffSummary(mod, metadata, state);

        _tagSelection.Clear();
        foreach (var tag in metadata.Tags)
            _tagSelection.Add(tag);

        _excludePatterns.Clear();
        _excludePatterns.AddRange(metadata.Exclude);

        _visibilityValue = metadata.Visibility ?? "private";
        _autoOpenWorkshopAfterUpload = metadata.OpenWorkshopAfterUpload;
        _forceContentUpload = metadata.Update.ForceContent;
        _metadataLanguage = "english";

        InitializeUpdateChecks(metadata);

        // Zone A: Sticky Mod Summary & Binding Header
        _workspaceHost.AddChild(BuildStickyModHeader(mod, metadata, state));

        // Zone B: Segmented Workspace Tab Bar + Active Tab Scroll Viewport
        _workspaceHost.AddChild(BuildWorkspaceTabBar());

        var (tabScroll, tabContentHost) = WorkshopUiTheme.CreateScrollableColumn(8, expandVertically: true);
        _tabScroll = tabScroll;
        _workspaceHost.AddChild(tabScroll);

        var publishTab = BuildPublishAndReviewTab(mod, metadata, state);
        var listingTab = BuildStoreListingTab(mod, metadata);
        var mediaTab = BuildMediaAndTagsTab(mod, metadata);
        var packageTab = BuildPackageAndDepsTab(mod, metadata, state);

        _tabPages = [publishTab, listingTab, mediaTab, packageTab];
        foreach (var page in _tabPages)
            tabContentHost.AddChild(page);

        SwitchWorkspaceTab(Math.Clamp(_activeTabIndex, 0, _tabPages.Length - 1));

        // Zone C: Sticky Action Footer
        _workspaceHost.AddChild(BuildStickyActionFooter());

        RefreshAllChangeIndicators();
        UpdateWorkshopPageButtons();

        _ = ResolveDependencyTitlesAsync();
        _ = RefreshUploadPermissionAsync();
        _ = RefreshReviewStatusAsync(false);
        _ = EnsureRemoteBaselineAsync(mod);
    }

    private void InitializeUpdateChecks(WorkshopMetadata metadata)
    {
        _updateChecks["title"] = metadata.Update.Title;
        _updateChecks["description"] = metadata.Update.Description;
        _updateChecks["visibility"] = metadata.Update.Visibility;
        _updateChecks["tags"] = metadata.Update.Tags;
        _updateChecks["preview"] = metadata.Update.Preview;
        _updateChecks["additionalPreviews"] = metadata.Update.AdditionalPreviews;
        _updateChecks["content"] = metadata.Update.Content;
        _updateChecks["dependencies"] = metadata.Update.Dependencies;
        _updateChecks["localized"] = metadata.Update.Localized;
    }

    private Control BuildWorkspaceTabBar()
    {
        var group = new ButtonGroup();
        string[] labels =
        [
            T("Publish & Review"),
            T("Store Listing"),
            T("Media & Tags"),
            T("Package & Deps")
        ];

        _tabButtons = new Button[labels.Length];
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var button = ModSettingsUiControlTheming.CreateSegmentedToggleButton(labels[i], index == _activeTabIndex, group);
            button.CustomMinimumSize = new Vector2(0f, 32f);
            RitsuShellThemeBinding.Attach(button, _ => button.AddThemeFontSizeOverride("font_size", 14),
                applyImmediately: true);
            button.Pressed += () => SwitchWorkspaceTab(index);
            _tabButtons[i] = button;
        }

        var row = ModSettingsUiControlTheming.CreateSegmentedButtonRow(_tabButtons);
        row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return row;
    }

    private void SwitchWorkspaceTab(int tabIndex)
    {
        if (_tabPages.Length == 0)
            return;

        _activeTabIndex = Math.Clamp(tabIndex, 0, _tabPages.Length - 1);
        for (var i = 0; i < _tabPages.Length; i++)
        {
            if (IsInstanceValid(_tabPages[i]))
                _tabPages[i].Visible = i == _activeTabIndex;
            if (i < _tabButtons.Length && IsInstanceValid(_tabButtons[i]))
                _tabButtons[i].ButtonPressed = i == _activeTabIndex;
        }

        if (_tabScroll != null && IsInstanceValid(_tabScroll))
            _tabScroll.ScrollVertical = 0;
    }

    private Control BuildStickyActionFooter()
    {
        var tray = WorkshopUiTheme.CreateToolbarTray(10, 6);
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddThemeConstantOverride("separation", 8);

        _activityLabel = WorkshopUiTheme.CreateSecondaryLabel(T("Idle"), false, trimEllipsis: true);
        _activityLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(_activityLabel);

        var saveButton = WorkshopUiTheme.CreateActionButton(T("Save Metadata"), SaveMetadata,
            ModSettingsButtonTone.Normal, 0f, 34f);
        var uploadInfo = CreateUploadButton(T("Upload Info"), WorkshopUploadMode.MetadataOnly,
            ModSettingsButtonTone.Normal);
        var uploadFull = CreateUploadButton(T("Upload Content + Info"), WorkshopUploadMode.Full,
            ModSettingsButtonTone.Accent);

        row.AddChild(saveButton);
        row.AddChild(uploadInfo);
        row.AddChild(uploadFull);

        tray.AddChild(row);
        return tray;
    }

    private void CloseActiveModal()
    {
        _activeModal?.Close();
        _activeModal = null;
    }

    private void DisposeTooltipLeases()
    {
        foreach (var lease in _tooltipLeases)
            lease.Dispose();
        _tooltipLeases.Clear();
    }

    private static void OpenExternalUrl(string url)
    {
        PlatformUtil.OpenUrl(url);
    }

    private void OpenModRulesPage()
    {
        OpenExternalUrl(WorkshopReviewStatusParser.RulesPageUrl);
    }

    private void SetActivity(string text, WorkshopStatusTone tone = WorkshopStatusTone.Neutral)
    {
        if (_activityLabel == null || !IsInstanceValid(_activityLabel))
            return;

        _activityLabel.Text = text;
        _activityLabel.TooltipText = text;
        var theme = RitsuShellTheme.Current;
        _activityLabel.AddThemeColorOverride("font_color",
            tone == WorkshopStatusTone.Neutral
                ? theme.Text.LabelSecondary
                : WorkshopUiTheme.ResolveStatusColor(theme, tone));
    }

    private void Fail(string label, Exception ex)
    {
        SetActivity($"{label}: {ex.Message}", WorkshopStatusTone.Danger);
        Main.Logger.Error($"[Audit] Operation failed. Error={ex}");
    }

    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren())
            child.QueueFree();
    }

    private static string ReadText(string path, string fallback)
    {
        return File.Exists(path) ? File.ReadAllText(path) : fallback;
    }

    private static string? BlankToNull(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string FormatKeys(IEnumerable<string> keys)
    {
        var values = keys
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return values.Length == 0 ? "<none>" : string.Join(",", values);
    }

    private static string T(string key)
    {
        return WorkshopUploaderText.Resolve(key, key);
    }

    private enum ContentFileStatus
    {
        New,
        Modified,
        Unchanged,
        Deleted
    }

    private enum WorkshopLegalAgreementOpenResult
    {
        Failed,
        SteamOverlay,
        ExternalBrowser
    }
}
