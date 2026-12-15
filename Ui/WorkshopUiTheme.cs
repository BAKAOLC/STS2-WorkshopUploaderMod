using Godot;
using STS2RitsuLib.Settings;
using STS2RitsuLib.Ui.Controls;
using STS2RitsuLib.Ui.Icons;
using STS2RitsuLib.Ui.Layout;
using STS2RitsuLib.Ui.Shell;
using STS2RitsuLib.Ui.Shell.Theme;

namespace STS2WorkshopUploader.Ui;

internal enum WorkshopStatusTone
{
    Neutral,
    Info,
    Positive,
    Warning,
    Danger
}

internal static class WorkshopUiTheme
{
    public const int CardGap = 7;
    public const int RowGap = 6;
    public const int TightGap = 4;

    public static Color ResolveStatusColor(RitsuShellTheme theme, WorkshopStatusTone tone)
    {
        var isLightTheme = theme.Surface.Content.Luminance >= 0.5f;
        return tone switch
        {
            WorkshopStatusTone.Info => theme.Component.TextButton.Accent.Fg,
            WorkshopStatusTone.Positive => isLightTheme
                ? new Color(0.13f, 0.52f, 0.27f)
                : new Color(0.45f, 0.85f, 0.58f),
            WorkshopStatusTone.Warning => isLightTheme
                ? new Color(0.66f, 0.40f, 0.05f)
                : new Color(0.96f, 0.76f, 0.36f),
            WorkshopStatusTone.Danger => theme.Component.TextButton.Danger.Fg,
            _ => theme.Text.LabelSecondary
        };
    }

    public static PanelContainer CreateFramedPane(bool sidebar)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(panel, theme =>
        {
            panel.AddThemeStyleboxOverride("panel",
                RitsuShellPanelStyles.CreateFramedSurface(
                    sidebar ? theme.Surface.Sidebar : theme.Surface.Content,
                    theme.Metric.Radius.Default));
        }, applyImmediately: true);
        return panel;
    }

    public static (PanelContainer Panel, VBoxContainer Body) CreateCard(int padX = 11, int padY = 8)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(panel, _ =>
        {
            var style = (StyleBoxFlat)RitsuShellChromeStyles.CreateSurfaceStyle().Duplicate();
            style.ContentMarginLeft = padX;
            style.ContentMarginRight = padX;
            style.ContentMarginTop = padY;
            style.ContentMarginBottom = padY;
            panel.AddThemeStyleboxOverride("panel", style);
        }, applyImmediately: true);

        var body = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        body.AddThemeConstantOverride("separation", CardGap);
        panel.AddChild(body);
        return (panel, body);
    }

    public static (PanelContainer Panel, VBoxContainer Body) CreateInsetCard(int padX = 10, int padY = 8)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(panel, _ =>
        {
            var style = (StyleBoxFlat)RitsuShellChromeStyles.CreateInsetSurfaceStyle().Duplicate();
            style.ContentMarginLeft = padX;
            style.ContentMarginRight = padX;
            style.ContentMarginTop = padY;
            style.ContentMarginBottom = padY;
            panel.AddThemeStyleboxOverride("panel", style);
        }, applyImmediately: true);

        var body = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        body.AddThemeConstantOverride("separation", RowGap);
        panel.AddChild(body);
        return (panel, body);
    }

    public static PanelContainer CreateToolbarTray(int padX = 12, int padY = 6)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(panel, _ =>
        {
            var style = (StyleBoxFlat)RitsuShellChromeStyles.CreatePageToolbarTrayStyle().Duplicate();
            style.ContentMarginLeft = padX;
            style.ContentMarginRight = padX;
            style.ContentMarginTop = padY;
            style.ContentMarginBottom = padY;
            panel.AddThemeStyleboxOverride("panel", style);
        }, applyImmediately: true);
        return panel;
    }

    public static (PanelContainer Panel, ColorRect AccentBar, VBoxContainer Body) CreateAccentBanner(
        WorkshopStatusTone initialTone,
        int padX = 10,
        int padY = 6)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var accentBar = new ColorRect
        {
            CustomMinimumSize = new Vector2(3f, 0f),
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var body = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        body.AddThemeConstantOverride("separation", 3);

        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        row.AddThemeConstantOverride("separation", 8);
        row.AddChild(accentBar);
        row.AddChild(body);
        panel.AddChild(row);

        ApplyAccentBannerTone(panel, accentBar, initialTone, padX, padY);
        return (panel, accentBar, body);
    }

    public static void ApplyAccentBannerTone(
        PanelContainer panel,
        ColorRect accentBar,
        WorkshopStatusTone tone,
        int padX = 10,
        int padY = 6)
    {
        var theme = RitsuShellTheme.Current;
        var accent = ResolveStatusColor(theme, tone);
        accentBar.Color = accent;
        var style = (StyleBoxFlat)RitsuShellChromeStyles.CreateInsetSurfaceStyle().Duplicate();
        style.BgColor = style.BgColor.Lerp(accent, tone == WorkshopStatusTone.Neutral ? 0.04f : 0.11f);
        style.BorderColor = style.BorderColor.Lerp(accent, tone == WorkshopStatusTone.Neutral ? 0.12f : 0.45f);
        style.ContentMarginLeft = padX;
        style.ContentMarginRight = padX;
        style.ContentMarginTop = padY;
        style.ContentMarginBottom = padY;
        panel.AddThemeStyleboxOverride("panel", style);
    }

    public static (RitsuScrollContainer Scroll, VBoxContainer Content) CreateScrollableColumn(
        int separation = CardGap,
        RitsuScrollGutterMode gutterMode = RitsuScrollGutterMode.WhenScrollbarVisible,
        bool expandVertically = false)
    {
        var scroll = new RitsuScrollContainer
        {
            GutterMode = gutterMode,
            FollowFocus = true
        };
        var content = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = expandVertically
                ? Control.SizeFlags.ExpandFill
                : Control.SizeFlags.Fill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        content.AddThemeConstantOverride("separation", separation);
        var frame = scroll.EnsureContentFrame();
        if (expandVertically)
            frame.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        frame.AddChild(content);
        return (scroll, content);
    }

    public static Label CreateTitleLabel(string text, int fontSize = 20, bool wrap = false, bool trimEllipsis = true)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            TextOverrunBehavior = !wrap && trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.BodyBold);
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeColorOverride("font_color", theme.Text.RichTitle);
        }, applyImmediately: true);
        return label;
    }

    public static Label CreateSectionHeading(string text, bool trimEllipsis = true)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = TextServer.AutowrapMode.Off,
            TextOverrunBehavior = trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.BodyBold);
            label.AddThemeFontSizeOverride("font_size", Math.Clamp(theme.Metric.FontSize.HeaderTitle - 5, 14, 16));
            label.AddThemeColorOverride("font_color", theme.Text.RichTitle);
        }, applyImmediately: true);
        return label;
    }

    public static Label CreateStrongLabel(string text, bool wrap = false, bool trimEllipsis = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            TextOverrunBehavior = !wrap && trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.BodyBold);
            label.AddThemeFontSizeOverride("font_size", Math.Clamp(theme.Metric.FontSize.ValueLabel - 3, 13, 15));
            label.AddThemeColorOverride("font_color", theme.Text.LabelPrimary);
        }, applyImmediately: true);
        return label;
    }

    public static Label CreateBodyLabel(string text, bool wrap = true, bool trimEllipsis = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            TextOverrunBehavior = !wrap && trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.Body);
            label.AddThemeFontSizeOverride("font_size", Math.Clamp(theme.Metric.FontSize.ValueLabel - 3, 13, 15));
            label.AddThemeColorOverride("font_color", theme.Text.LabelPrimary);
        }, applyImmediately: true);
        return label;
    }

    public static Label CreateSecondaryLabel(string text, bool wrap = true, bool trimEllipsis = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            TextOverrunBehavior = !wrap && trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.Body);
            label.AddThemeFontSizeOverride("font_size", Math.Clamp(theme.Metric.FontSize.Secondary - 2, 12, 14));
            label.AddThemeColorOverride("font_color", theme.Text.LabelSecondary);
        }, applyImmediately: true);
        return label;
    }

    public static Label CreateHintLabel(string text, bool wrap = true, bool trimEllipsis = false)
    {
        var label = new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            TextOverrunBehavior = !wrap && trimEllipsis
                ? TextServer.OverrunBehavior.TrimEllipsis
                : TextServer.OverrunBehavior.NoTrimming,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        RitsuShellThemeBinding.Attach(label, theme =>
        {
            label.AddThemeFontOverride("font", theme.Font.Body);
            label.AddThemeFontSizeOverride("font_size", Math.Clamp(theme.Metric.FontSize.HintSmall - 1, 11, 13));
            label.AddThemeColorOverride("font_color", theme.Text.Hint);
        }, applyImmediately: true);
        return label;
    }

    public static void FitButtonWidth(
        Button button,
        float minWidth,
        float minHeight,
        bool isCompact,
        RitsuShellTheme? theme = null)
    {
        var resolvedTheme = theme ?? RitsuShellTheme.Current;
        var font = resolvedTheme.Font.BodyBold ?? button.GetThemeFont("font");
        var fontSize = isCompact ? 13 : 14;
        button.AddThemeFontSizeOverride("font_size", fontSize);

        var textWidth = font != null && !string.IsNullOrEmpty(button.Text)
            ? font.GetStringSize(button.Text, HorizontalAlignment.Left, -1f, fontSize).X
            : 0f;

        var horizontalPadding = isCompact ? 18f : 24f;
        if (button.GetThemeStylebox("normal") is StyleBoxFlat style &&
            style.ContentMarginLeft >= 0f &&
            style.ContentMarginRight >= 0f)
        {
            horizontalPadding = style.ContentMarginLeft + style.ContentMarginRight;
        }

        var measuredWidth = textWidth + horizontalPadding + 12f;
        button.CustomMinimumSize = new Vector2(MathF.Ceiling(Math.Max(minWidth, measuredWidth)), minHeight);
    }

    public static void SetButtonText(
        Button button,
        string text,
        bool isCompact,
        float minWidth = 0f,
        float minHeight = 0f)
    {
        if (!string.IsNullOrEmpty(button.TooltipText) &&
            string.Equals(button.TooltipText, button.Text, StringComparison.Ordinal))
            button.TooltipText = text;
        button.Text = text;
        var resolvedHeight = minHeight > 0f ? minHeight : button.CustomMinimumSize.Y;
        FitButtonWidth(button, minWidth, resolvedHeight, isCompact);
    }

    public static ModSettingsTextButton CreateActionButton(
        string text,
        Action action,
        ModSettingsButtonTone tone = ModSettingsButtonTone.Normal,
        float minWidth = 0f,
        float minHeight = 34f,
        bool expand = false)
    {
        var button = new ModSettingsTextButton(text, tone, action)
        {
            CustomMinimumSize = new Vector2(minWidth, minHeight),
            SizeFlagsHorizontal = expand ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkEnd,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        if (!expand)
            RitsuShellThemeBinding.Attach(
                button,
                theme => FitButtonWidth(button, minWidth, minHeight, isCompact: false, theme),
                applyImmediately: true);
        else
            RitsuShellThemeBinding.Attach(
                button,
                _ => button.AddThemeFontSizeOverride("font_size", 14),
                applyImmediately: true);
        return button;
    }

    public static ModSettingsMiniButton CreateCompactButton(
        string text,
        Action action,
        float minWidth = 0f,
        float minHeight = 28f)
    {
        var button = new ModSettingsMiniButton(text, action)
        {
            CustomMinimumSize = new Vector2(minWidth, minHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        RitsuShellThemeBinding.Attach(
            button,
            theme => FitButtonWidth(button, minWidth, minHeight, isCompact: true, theme),
            applyImmediately: true);
        return button;
    }

    public static RitsuIconButton CreateIconButton(
        RitsuUiGlyph glyph,
        string tooltip,
        Action action,
        ModSettingsButtonTone tone = ModSettingsButtonTone.Normal,
        float size = 30f,
        int iconSize = 14)
    {
        var button = new RitsuIconButton(size, size);
        button.ConfigureGlyph(glyph, tooltip, tone, iconSize);
        button.Pressed += action;
        return button;
    }

    public static Button CreateLinkButton(string text, Action onPressed, string? tooltip = null)
    {
        var link = new Button
        {
            Text = text,
            Flat = true,
            FocusMode = Control.FocusModeEnum.All,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = tooltip ?? text
        };
        link.Pressed += onPressed;
        RitsuShellThemeBinding.Attach(link, theme =>
        {
            var normalColor = theme.Component.TextButton.Accent.Fg;
            var highlightColor = theme.Text.HoverHighlight;
            var normalStyle = CreateLinkUnderlineStyle(normalColor);
            var highlightStyle = CreateLinkUnderlineStyle(highlightColor);

            link.AddThemeStyleboxOverride("normal", normalStyle);
            link.AddThemeStyleboxOverride("hover", highlightStyle);
            link.AddThemeStyleboxOverride("pressed", highlightStyle);
            link.AddThemeStyleboxOverride("focus", highlightStyle);
            link.AddThemeStyleboxOverride("hover_pressed", highlightStyle);
            link.AddThemeFontOverride("font", theme.Font.Body);
            link.AddThemeFontSizeOverride("font_size", 13);
            link.AddThemeColorOverride("font_color", normalColor);
            link.AddThemeColorOverride("font_hover_color", highlightColor);
            link.AddThemeColorOverride("font_pressed_color", highlightColor);
            link.AddThemeColorOverride("font_focus_color", highlightColor);
            link.AddThemeColorOverride("font_hover_pressed_color", highlightColor);
        }, applyImmediately: true);
        return link;
    }

    private static StyleBoxFlat CreateLinkUnderlineStyle(Color underlineColor)
    {
        return new StyleBoxFlat
        {
            BgColor = Colors.Transparent,
            BorderColor = underlineColor,
            BorderWidthLeft = 0,
            BorderWidthTop = 0,
            BorderWidthRight = 0,
            BorderWidthBottom = 1,
            ContentMarginLeft = 0,
            ContentMarginTop = 0,
            ContentMarginRight = 0,
            ContentMarginBottom = 1
        };
    }

    public static LineEdit CreateLineEdit(string value, string placeholder = "", float minWidth = 120f,
        float minHeight = 32f)
    {
        var edit = ModSettingsUiControlTheming.CreateStyledLineEdit(value, placeholder, minWidth, minHeight);
        edit.SelectAllOnFocus = false;
        edit.CaretColumn = value.Length;
        RitsuShellThemeBinding.Attach(edit, _ => edit.AddThemeFontSizeOverride("font_size", 14),
            applyImmediately: true);
        return edit;
    }

    public static TextEdit CreateTextEdit(string value, float minHeight = 190f, int fontSize = 15)
    {
        var text = new TextEdit
        {
            Text = value,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, minHeight),
            WrapMode = TextEdit.LineWrappingMode.Boundary
        };
        RitsuShellThemeBinding.Attach(text, theme =>
        {
            ModSettingsUiControlTheming.ApplyEntryTextEditValueFieldTheme(text, theme.Font.Body, fontSize);
        }, applyImmediately: true);
        return text;
    }

    public static ModSettingsDropdownChoiceControl<string> CreateDropdown(
        IReadOnlyList<(string Value, string Label)> options,
        string value,
        Action<string> onChanged,
        float minWidth = 160f,
        float minHeight = 40f)
    {
        return new ModSettingsDropdownChoiceControl<string>(
            options.Select(static option => (option.Value, option.Label)).ToArray(),
            value,
            onChanged)
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.Fill,
            CustomMinimumSize = new Vector2(minWidth, minHeight)
        };
    }

    public static Control CreateLabeledToggle(
        string labelText,
        bool initialValue,
        Action<bool> onChanged,
        string? tooltip = null)
    {
        var row = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        row.AddThemeConstantOverride("separation", RowGap);

        var label = CreateSecondaryLabel(labelText);
        if (!string.IsNullOrWhiteSpace(tooltip))
            label.TooltipText = tooltip;
        row.AddChild(label);

        var toggle = new ModSettingsToggleControl(initialValue, onChanged)
        {
            CustomMinimumSize = new Vector2(56f, 28f),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        if (!string.IsNullOrWhiteSpace(tooltip))
            row.TooltipText = tooltip;
        row.AddChild(toggle);
        return row;
    }

    public static MarginContainer WrapWithMargin(Control child, int left, int top, int right, int bottom)
    {
        var wrap = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        wrap.AddThemeConstantOverride("margin_left", left);
        wrap.AddThemeConstantOverride("margin_top", top);
        wrap.AddThemeConstantOverride("margin_right", right);
        wrap.AddThemeConstantOverride("margin_bottom", bottom);
        wrap.AddChild(child);
        return wrap;
    }

    public static MarginContainer WrapWithMargin(Control child, int margin)
    {
        return WrapWithMargin(child, margin, margin, margin, margin);
    }

    public static void AttachTreeTheme(Tree tree)
    {
        RitsuShellThemeBinding.Attach(tree, theme =>
        {
            tree.AddThemeStyleboxOverride("panel", RitsuShellChromeStyles.CreateInsetSurfaceStyle());
            tree.AddThemeFontOverride("font", theme.Font.Body);
            tree.AddThemeFontOverride("title_button_font", theme.Font.BodyBold);
            tree.AddThemeFontSizeOverride("font_size", theme.Metric.FontSize.Secondary);
            tree.AddThemeFontSizeOverride("title_button_font_size", theme.Metric.FontSize.Secondary);
            tree.AddThemeColorOverride("font_color", theme.Text.LabelPrimary);
            tree.AddThemeColorOverride("font_selected_color", theme.Text.HoverHighlight);
            tree.AddThemeColorOverride("title_button_color", theme.Text.RichTitle);
            tree.AddThemeColorOverride("children_hl_line_color", theme.Color.Divider);
            tree.AddThemeConstantOverride("v_separation", 6);
            tree.AddThemeConstantOverride("h_separation", 12);
            tree.AddThemeConstantOverride("item_margin", 8);
            tree.AddThemeConstantOverride("button_margin", 6);
        }, applyImmediately: true);
    }

    public static ColorRect CreateDivider()
    {
        return RitsuControlFactory.CreateDivider();
    }
}

internal sealed partial class WorkshopStatusPill : PanelContainer
{
    private readonly Label _label;
    private WorkshopStatusTone _tone;

    public WorkshopStatusPill() : this(string.Empty)
    {
    }

    public WorkshopStatusPill(string text, WorkshopStatusTone tone = WorkshopStatusTone.Neutral, bool compact = false)
    {
        _tone = tone;
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        MouseFilter = MouseFilterEnum.Pass;

        _label = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.Off,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_label);

        RitsuShellThemeBinding.Attach(this, theme => ApplyStyle(theme, compact), applyImmediately: true);
    }

    public bool IsCompact { get; private set; }

    public static WorkshopStatusPill CreateCompact(string text, WorkshopStatusTone tone = WorkshopStatusTone.Neutral)
    {
        var pill = new WorkshopStatusPill(text, tone, true) { IsCompact = true };
        return pill;
    }

    public void SetState(string text, WorkshopStatusTone tone, string? tooltip = null)
    {
        _tone = tone;
        _label.Text = text;
        if (tooltip != null)
            TooltipText = tooltip;
        ApplyStyle(RitsuShellTheme.Current, IsCompact);
    }

    private void ApplyStyle(RitsuShellTheme theme, bool compact)
    {
        IsCompact = compact;
        var accent = WorkshopUiTheme.ResolveStatusColor(theme, _tone);
        var style = (StyleBoxFlat)RitsuShellChromeStyles.CreatePillStyle().Duplicate();
        style.BgColor = style.BgColor.Lerp(accent, _tone == WorkshopStatusTone.Neutral ? 0.04f : 0.16f);
        style.BorderColor = style.BorderColor.Lerp(accent, _tone == WorkshopStatusTone.Neutral ? 0.18f : 0.62f);
        style.ContentMarginLeft = compact ? 6 : 8;
        style.ContentMarginRight = compact ? 6 : 8;
        style.ContentMarginTop = compact ? 1 : 2;
        style.ContentMarginBottom = compact ? 1 : 2;
        AddThemeStyleboxOverride("panel", style);

        _label.AddThemeFontOverride("font", theme.Font.BodyBold);
        _label.AddThemeFontSizeOverride("font_size", compact ? 11 : 12);
        _label.AddThemeColorOverride("font_color",
            _tone == WorkshopStatusTone.Neutral ? theme.Text.LabelSecondary : accent);
    }
}
