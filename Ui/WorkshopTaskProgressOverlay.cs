using Godot;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui;
using STS2RitsuLib.Ui.Shell;
using STS2RitsuLib.Ui.Shell.Theme;

namespace STS2WorkshopUploader.Ui;

/// <summary>
/// Blocking task progress overlay hosted on RitsuLib's BlockingProgress layer and integrated with
/// RitsuBlockingOverlayRegistry and RitsuShellThemeBinding.
/// </summary>
internal sealed partial class WorkshopTaskProgressOverlay : CanvasLayer
{
    private readonly ModSettingsTextButton _closeButton;
    private readonly Label _detailLabel;
    private readonly ColorRect _dim;
    private readonly PanelContainer _errorBanner;
    private readonly ColorRect _errorBar;
    private readonly Label _errorLabel;
    private readonly PanelContainer _panel;
    private readonly ProgressBar _progressBar;
    private readonly Control _shield;
    private readonly Label _stageLabel;
    private readonly Label _titleLabel;
    private IDisposable? _blockingLease;

    public WorkshopTaskProgressOverlay() : this("Close")
    {
    }

    public WorkshopTaskProgressOverlay(string closeLabel)
    {
        Name = "WorkshopTaskProgressOverlay";
        Layer = RitsuUiLayer.BlockingProgress;
        Visible = false;
        ProcessMode = ProcessModeEnum.Always;

        _shield = new OverlayShield(this)
        {
            Name = "Shield",
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.All
        };
        _shield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_shield);

        _dim = new ColorRect
        {
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _dim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _shield.AddChild(_dim);

        var center = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _shield.AddChild(center);

        _panel = new PanelContainer
        {
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        center.AddChild(_panel);

        var stack = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(560f, 0f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        stack.AddThemeConstantOverride("separation", 12);
        _panel.AddChild(WorkshopUiTheme.WrapWithMargin(stack, 22, 20, 22, 20));

        _titleLabel = WorkshopUiTheme.CreateTitleLabel("", 22, true);
        _stageLabel = WorkshopUiTheme.CreateStrongLabel("", true);
        _detailLabel = WorkshopUiTheme.CreateSecondaryLabel("", true);

        _progressBar = new ProgressBar
        {
            MinValue = 0,
            MaxValue = 100,
            ShowPercentage = true,
            CustomMinimumSize = new Vector2(0f, 22f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };

        var (errorBanner, errorBar, errorBody) = WorkshopUiTheme.CreateAccentBanner(WorkshopStatusTone.Danger);
        _errorBanner = errorBanner;
        _errorBar = errorBar;
        _errorBanner.Visible = false;
        _errorLabel = WorkshopUiTheme.CreateBodyLabel("", true);
        errorBody.AddChild(_errorLabel);

        var footer = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.End
        };
        _closeButton = WorkshopUiTheme.CreateActionButton(closeLabel, End, ModSettingsButtonTone.Normal, 112f, 38f);
        _closeButton.Visible = false;
        footer.AddChild(_closeButton);

        stack.AddChild(_titleLabel);
        stack.AddChild(_stageLabel);
        stack.AddChild(_detailLabel);
        stack.AddChild(_progressBar);
        stack.AddChild(_errorBanner);
        stack.AddChild(footer);

        RitsuShellThemeBinding.Attach(_shield, ApplyTheme, applyImmediately: true);
    }

    public bool IsActive => Visible;
    public bool CanDismiss => Visible && _closeButton.Visible;

    public void Begin(string title)
    {
        _titleLabel.Text = title;
        _stageLabel.Text = "";
        _detailLabel.Text = "";
        _progressBar.Value = 0;
        _errorLabel.Text = "";
        _errorBanner.Visible = false;
        _closeButton.Visible = false;
        UpdatePanelMinWidth();
        Visible = true;
        _blockingLease ??= RitsuBlockingOverlayRegistry.Acquire(this);
        _shield.GrabFocus();
    }

    public void UpdateProgress(string stage, string detail, double percent)
    {
        if (!Visible)
            return;

        _stageLabel.Text = stage;
        _detailLabel.Text = detail;
        _detailLabel.Visible = !string.IsNullOrWhiteSpace(detail);
        _progressBar.Value = Math.Clamp(percent, 0d, 100d);
    }

    public double CurrentProgress => _progressBar.Value;

    public void ShowError(string title, string stage, string errorMessage)
    {
        if (!Visible)
            Begin(title);

        _titleLabel.Text = title;
        _stageLabel.Text = stage;
        _detailLabel.Text = "";
        _detailLabel.Visible = false;
        _progressBar.Value = 100;
        _errorLabel.Text = errorMessage;
        _errorBanner.Visible = true;
        _closeButton.Visible = true;
        ApplyTheme(RitsuShellTheme.Current);
        Callable.From(() =>
        {
            if (IsInstanceValid(_closeButton) && _closeButton.IsVisibleInTree())
                _closeButton.GrabFocus();
        }).CallDeferred();
    }

    public void End()
    {
        Visible = false;
        _blockingLease?.Dispose();
        _blockingLease = null;
    }

    public override void _ExitTree()
    {
        _blockingLease?.Dispose();
        _blockingLease = null;
        base._ExitTree();
    }

    private void UpdatePanelMinWidth()
    {
        var viewport = GetViewport();
        if (viewport == null)
            return;

        var maxWidth = Math.Max(340f, viewport.GetVisibleRect().Size.X - 120f);
        if (_panel.GetChildOrNull<MarginContainer>(0)?.GetChildOrNull<VBoxContainer>(0) is { } stack)
            stack.CustomMinimumSize = new Vector2(Mathf.Min(600f, maxWidth), 0f);
    }

    private void ApplyTheme(RitsuShellTheme theme)
    {
        if (!IsInstanceValid(_panel))
            return;

        _dim.Color = theme.Color.ModalBackdrop;
        _panel.AddThemeStyleboxOverride("panel",
            RitsuShellPanelStyles.CreateFramedSurface(theme.Surface.Content, theme.Metric.Radius.Overlay));

        var bg = (StyleBoxFlat)RitsuShellChromeStyles.CreateInsetSurfaceStyle().Duplicate();
        bg.ContentMarginLeft = 0;
        bg.ContentMarginRight = 0;
        bg.ContentMarginTop = 0;
        bg.ContentMarginBottom = 0;
        var fill = (StyleBoxFlat)bg.Duplicate();
        fill.BgColor = theme.Component.TextButton.Accent.Fg;
        fill.BorderColor = theme.Component.TextButton.Accent.Fg;
        _progressBar.AddThemeStyleboxOverride("background", bg);
        _progressBar.AddThemeStyleboxOverride("fill", fill);
        _progressBar.AddThemeFontOverride("font", theme.Font.BodyBold);
        _progressBar.AddThemeFontSizeOverride("font_size", Math.Max(12, theme.Metric.FontSize.HintSmall));
        _progressBar.AddThemeColorOverride("font_color", theme.Text.LabelPrimary);

        WorkshopUiTheme.ApplyAccentBannerTone(_errorBanner, _errorBar, WorkshopStatusTone.Danger);
        _errorLabel.AddThemeColorOverride("font_color", WorkshopUiTheme.ResolveStatusColor(theme, WorkshopStatusTone.Danger));
    }

    private sealed partial class OverlayShield : Control
    {
        private readonly WorkshopTaskProgressOverlay? _owner;

        public OverlayShield()
        {
        }

        public OverlayShield(WorkshopTaskProgressOverlay owner)
        {
            _owner = owner;
        }

        public override void _Ready()
        {
            SetProcessInput(true);
        }

        public override void _Input(InputEvent @event)
        {
            if (_owner == null || !_owner.IsActive)
                return;

            if (@event is not (InputEventKey or InputEventJoypadButton or InputEventJoypadMotion or InputEventAction))
                return;

            var isCancel = !@event.IsEcho() &&
                           (@event.IsActionPressed("ui_cancel") ||
                            @event is InputEventKey { Pressed: true, Keycode: Key.Escape });
            var isAccept = !@event.IsEcho() &&
                           (@event.IsActionPressed("ui_accept") ||
                            @event is InputEventKey { Pressed: true, Keycode: Key.Enter or Key.KpEnter });

            if (_owner.CanDismiss && (isCancel || isAccept))
                _owner.End();

            GetViewport()?.SetInputAsHandled();
        }
    }
}
