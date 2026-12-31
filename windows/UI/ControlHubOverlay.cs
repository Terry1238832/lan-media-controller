using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LanMediaController.Models;
using LanMediaController.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using UserControl = System.Windows.Controls.UserControl;

namespace LanMediaController.UI;

/// <summary>
/// Shared tactile WPF builders enforcing exact visual-to-hit-area alignment,
/// zero focus-box artifacts, generous hit targets (>= 42px), and smooth non-snapping sliders.
/// </summary>
internal static class HubUiKit
{
    public static readonly Color BgDeep = Color.FromRgb(10, 17, 32);
    public static readonly Color BgSurface = Color.FromRgb(17, 27, 47);
    public static readonly Color BgCard = Color.FromRgb(24, 37, 62);
    public static readonly Color BgCardHover = Color.FromRgb(34, 52, 84);
    public static readonly Color BgCardPressed = Color.FromRgb(45, 68, 108);
    public static readonly Color BorderSubtle = Color.FromArgb(46, 255, 255, 255);
    public static readonly Color AccentAmber = Color.FromRgb(233, 152, 83);
    public static readonly Color AccentAmberSoft = Color.FromArgb(45, 233, 152, 83);
    public static readonly Color AccentSage = Color.FromRgb(143, 207, 179);
    public static readonly Color DangerCoral = Color.FromRgb(240, 106, 106);
    public static readonly Color DangerBg = Color.FromArgb(38, 240, 106, 106);
    public static readonly Color DangerBgHover = Color.FromArgb(64, 240, 106, 106);
    public static readonly Color DangerBgPressed = Color.FromArgb(92, 240, 106, 106);
    public static readonly Color InkPrimary = Color.FromRgb(248, 250, 255);
    public static readonly Color InkSecondary = Color.FromRgb(176, 193, 219);
    public static readonly Color InkMuted = Color.FromRgb(132, 152, 182);

    public static SolidColorBrush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Creates a button whose visual rounded border fills 100% of the clickable bounds (no dead margins or overflow).
    /// </summary>
    public static Button CreateExactButton(
        object content,
        Color normalBg,
        Color hoverBg,
        Color pressedBg,
        Color borderColor,
        double cornerRadius = 12,
        Thickness? padding = null,
        double minHeight = 42,
        string? tooltip = null)
    {
        var btn = new Button
        {
            Content = content,
            MinHeight = minHeight,
            Padding = padding ?? new Thickness(14, 10, 14, 10),
            Background = Solid(normalBg),
            BorderBrush = Solid(borderColor),
            BorderThickness = new Thickness(1),
            Foreground = Solid(InkPrimary),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
            FocusVisualStyle = null,
            ToolTip = tooltip
        };

        var template = new ControlTemplate(typeof(Button));
        var rootBorder = new FrameworkElementFactory(typeof(Border));
        rootBorder.Name = "Chrome";
        rootBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
        rootBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        rootBorder.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        rootBorder.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        rootBorder.SetValue(Border.SnapsToDevicePixelsProperty, true);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        rootBorder.AppendChild(presenter);
        template.VisualTree = rootBorder;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Solid(hoverBg), "Chrome"));
        template.Triggers.Add(hoverTrigger);

        var pressTrigger = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressTrigger.Setters.Add(new Setter(Border.BackgroundProperty, Solid(pressedBg), "Chrome"));
        template.Triggers.Add(pressTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.42, "Chrome"));
        template.Triggers.Add(disabledTrigger);

        btn.Template = template;
        return btn;
    }

    /// <summary>
    /// Creates an action tile with clear icon, bold title, and concrete 1-line description inside exact button bounds.
    /// </summary>
    public static Button CreateActionTile(
        string glyph,
        string title,
        string subtitle,
        bool active = false,
        bool danger = false,
        string? tooltip = null)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconBadge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(10),
            Background = Solid(danger
                ? Color.FromArgb(52, 240, 106, 106)
                : (active ? Color.FromArgb(65, 233, 152, 83) : Color.FromArgb(24, 255, 255, 255))),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16,
                Foreground = Solid(danger ? DangerCoral : (active ? AccentAmber : InkPrimary)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = Solid(danger ? Color.FromRgb(255, 214, 214) : InkPrimary),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11.5,
            Foreground = Solid(danger ? Color.FromRgb(235, 168, 168) : InkSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        });

        Grid.SetColumn(iconBadge, 0);
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(iconBadge);
        grid.Children.Add(textStack);

        return CreateExactButton(
            grid,
            normalBg: danger ? DangerBg : (active ? AccentAmberSoft : BgCard),
            hoverBg: danger ? DangerBgHover : (active ? Color.FromArgb(72, 233, 152, 83) : BgCardHover),
            pressedBg: danger ? DangerBgPressed : (active ? Color.FromArgb(100, 233, 152, 83) : BgCardPressed),
            borderColor: danger ? Color.FromArgb(95, 240, 106, 106) : (active ? AccentAmber : BorderSubtle),
            cornerRadius: 14,
            padding: new Thickness(14, 12, 14, 12),
            minHeight: 64,
            tooltip: tooltip ?? $"{title}：{subtitle}");
    }

    /// <summary>
    /// Creates a tactile, non-sticky slider with click-anywhere jump (`IsMoveToPointEnabled`) and generous 36px hit height.
    /// </summary>
    public static Slider CreateTactileSlider(double value = 0.5, string? tooltip = null)
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 1,
            Value = Math.Clamp(value, 0, 1),
            SmallChange = 0.02,
            LargeChange = 0.1,
            IsMoveToPointEnabled = true,
            Height = 36,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
            FocusVisualStyle = null,
            ToolTip = tooltip
        };

        var template = new ControlTemplate(typeof(Slider));
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.SetValue(Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);

        var trackBg = new FrameworkElementFactory(typeof(Border));
        trackBg.SetValue(FrameworkElement.HeightProperty, 6.0);
        trackBg.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        trackBg.SetValue(Border.BackgroundProperty, Solid(Color.FromArgb(52, 255, 255, 255)));
        trackBg.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        grid.AppendChild(trackBg);

        var track = new FrameworkElementFactory(typeof(Track));
        track.Name = "PART_Track";

        var decBtn = new FrameworkElementFactory(typeof(RepeatButton));
        decBtn.SetValue(Control.TemplateProperty, BuildFilledBarTemplate(AccentAmber));
        decBtn.SetValue(Control.FocusableProperty, false);

        var incBtn = new FrameworkElementFactory(typeof(RepeatButton));
        incBtn.SetValue(Control.TemplateProperty, BuildTransparentTrackTemplate());
        incBtn.SetValue(Control.FocusableProperty, false);

        var thumb = new FrameworkElementFactory(typeof(Thumb));
        thumb.SetValue(FrameworkElement.WidthProperty, 20.0);
        thumb.SetValue(FrameworkElement.HeightProperty, 20.0);
        thumb.SetValue(Control.TemplateProperty, BuildThumbTemplate());

        track.SetValue(Track.DecreaseRepeatButtonProperty, decBtn);
        track.SetValue(Track.IncreaseRepeatButtonProperty, incBtn);
        track.SetValue(Track.ThumbProperty, thumb);
        grid.AppendChild(track);

        template.VisualTree = grid;
        slider.Template = template;
        return slider;
    }

    private static ControlTemplate BuildFilledBarTemplate(Color fill)
    {
        var t = new ControlTemplate(typeof(RepeatButton));
        var wrap = new FrameworkElementFactory(typeof(Grid));
        wrap.SetValue(Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        wrap.SetValue(FrameworkElement.HeightProperty, 34.0);
        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetValue(FrameworkElement.HeightProperty, 6.0);
        bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(3, 0, 0, 3));
        bar.SetValue(Border.BackgroundProperty, Solid(fill));
        bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        wrap.AppendChild(bar);
        t.VisualTree = wrap;
        return t;
    }

    private static ControlTemplate BuildTransparentTrackTemplate()
    {
        var t = new ControlTemplate(typeof(RepeatButton));
        var b = new FrameworkElementFactory(typeof(Border));
        b.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        b.SetValue(FrameworkElement.HeightProperty, 34.0);
        t.VisualTree = b;
        return t;
    }

    private static ControlTemplate BuildThumbTemplate()
    {
        var t = new ControlTemplate(typeof(Thumb));
        var outer = new FrameworkElementFactory(typeof(Border));
        outer.Name = "Dot";
        outer.SetValue(FrameworkElement.WidthProperty, 18.0);
        outer.SetValue(FrameworkElement.HeightProperty, 18.0);
        outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        outer.SetValue(Border.BackgroundProperty, Solid(InkPrimary));
        outer.SetValue(Border.BorderBrushProperty, Solid(AccentAmber));
        outer.SetValue(Border.BorderThicknessProperty, new Thickness(2.5));
        t.VisualTree = outer;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(FrameworkElement.WidthProperty, 20.0, "Dot"));
        hover.Setters.Add(new Setter(FrameworkElement.HeightProperty, 20.0, "Dot"));
        t.Triggers.Add(hover);
        return t;
    }
}

/// <summary>
/// Full-featured Phase 1 Control Hub overlay (Audio Mixer & Device Switching + Display Brightness & Guarded Power).
/// Automatically acquires scoped leases only while visible and releases them immediately on close.
/// </summary>
public sealed class ControlHubOverlay : UserControl
{
    private readonly SyncEngine _engine;
    private readonly Action _onClose;
    private readonly Action<string> _onToast;

    private readonly StackPanel _deviceBar = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _tabBar = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _contentBody = new();
    private readonly TextBlock _targetSubtitle = new();
    private readonly Border _confirmOverlay = new();
    private readonly TextBlock _confirmTitle = new();
    private readonly TextBlock _confirmDesc = new();
    private Action? _confirmAction;

    private readonly DispatcherTimer _leaseRefreshTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _countdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private string _targetDeviceId = "";
    private string _activeTab = "audio"; // "audio" | "display"
    private bool _isOpen;
    private AudioSnapshot? _audioSnap;
    private DisplayPowerSnapshot? _displaySnap;
    private string _lastSliderKey = "";
    private long _lastSliderSentMs;
    private long _sliderLockUntilMs;

    public ControlHubOverlay(SyncEngine engine, Action onClose, Action<string> onToast)
    {
        _engine = engine;
        _onClose = onClose;
        _onToast = onToast;

        _leaseRefreshTimer.Tick += async (_, _) => await RefreshActiveTabAsync(renewLease: true);
        _countdownTimer.Tick += (_, _) => TickPendingPowerCountdown();

        Content = BuildLayout();
    }

    public async void Open(string? preferredDeviceId = null, string? tab = null)
    {
        _isOpen = true;
        if (!string.IsNullOrWhiteSpace(preferredDeviceId)) _targetDeviceId = preferredDeviceId;
        if (string.IsNullOrWhiteSpace(_targetDeviceId)) _targetDeviceId = _engine.DeviceId;
        if (!string.IsNullOrWhiteSpace(tab)) _activeTab = tab;

        _confirmOverlay.Visibility = Visibility.Collapsed;
        RebuildDeviceBar();
        RebuildTabs();
        RenderLoadingState();

        _leaseRefreshTimer.Start();
        await RefreshActiveTabAsync(renewLease: true);
    }

    public void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;
        _leaseRefreshTimer.Stop();
        _countdownTimer.Stop();
        _confirmOverlay.Visibility = Visibility.Collapsed;
        var prev = _targetDeviceId;
        if (!string.IsNullOrEmpty(prev))
            _ = _engine.ReleaseLeaseAsync(prev);
        _onClose();
    }

    public void RefreshDevices()
    {
        if (!_isOpen) return;
        RebuildDeviceBar();
    }

    private UIElement BuildLayout()
    {
        var root = new Grid { Background = HubUiKit.Solid(Color.FromArgb(228, 7, 13, 25)) };

        var card = new Border
        {
            MaxWidth = 860,
            Margin = new Thickness(24, 20, 24, 20),
            CornerRadius = new CornerRadius(22),
            Background = HubUiKit.Solid(HubUiKit.BgSurface),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 20, 24, 20)
        };

        var dock = new DockPanel();

        // Header
        var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel();
        titleStack.Children.Add(new TextBlock
        {
            Text = "聚合中控台",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Foreground = HubUiKit.Solid(HubUiKit.InkPrimary)
        });
        _targetSubtitle.FontSize = 12.5;
        _targetSubtitle.Foreground = HubUiKit.Solid(HubUiKit.InkSecondary);
        _targetSubtitle.Margin = new Thickness(0, 3, 0, 0);
        _targetSubtitle.Text = "按需租约采集 · 切离页面自动归零释放资源";
        titleStack.Children.Add(_targetSubtitle);

        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var refreshBtn = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE72C", "刷新"),
            HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 11, padding: new Thickness(12, 8, 12, 8), minHeight: 40, tooltip: "立即拉取目标设备最新状态");
        refreshBtn.Margin = new Thickness(0, 0, 8, 0);
        refreshBtn.Click += async (_, _) => await RefreshActiveTabAsync(renewLease: true);

        var closeBtn = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE711", "关闭"),
            HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 11, padding: new Thickness(12, 8, 12, 8), minHeight: 40, tooltip: "关闭中控台并返回声屿 (Esc)");
        closeBtn.Click += (_, _) => Close();

        headerActions.Children.Add(refreshBtn);
        headerActions.Children.Add(closeBtn);
        Grid.SetColumn(titleStack, 0);
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(titleStack);
        header.Children.Add(headerActions);
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);

        // Device switcher strip
        var devScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _deviceBar,
            Margin = new Thickness(0, 0, 0, 12)
        };
        DockPanel.SetDock(devScroll, Dock.Top);
        dock.Children.Add(devScroll);

        // Tab strip
        var tabWrap = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(4),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 16),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = _tabBar
        };
        DockPanel.SetDock(tabWrap, Dock.Top);
        dock.Children.Add(tabWrap);

        // Scrollable content body
        var bodyScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _contentBody
        };
        dock.Children.Add(bodyScroll);
        card.Child = dock;

        // Confirmation dialog overlay for destructive actions
        BuildConfirmOverlay();
        root.Children.Add(card);
        root.Children.Add(_confirmOverlay);
        return root;
    }

    private void BuildConfirmOverlay()
    {
        _confirmOverlay.Background = HubUiKit.Solid(Color.FromArgb(180, 4, 8, 18));
        _confirmOverlay.Visibility = Visibility.Collapsed;

        var dialog = new Border
        {
            Width = 390,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(18),
            Background = HubUiKit.Solid(HubUiKit.BgSurface),
            BorderBrush = HubUiKit.Solid(Color.FromArgb(110, 240, 106, 106)),
            BorderThickness = new Thickness(1.2),
            Padding = new Thickness(22, 20, 22, 20)
        };

        var stack = new StackPanel();
        _confirmTitle.FontSize = 18;
        _confirmTitle.FontWeight = FontWeights.Bold;
        _confirmTitle.Foreground = HubUiKit.Solid(HubUiKit.InkPrimary);
        _confirmDesc.FontSize = 13.5;
        _confirmDesc.Foreground = HubUiKit.Solid(HubUiKit.InkSecondary);
        _confirmDesc.TextWrapping = TextWrapping.Wrap;
        _confirmDesc.Margin = new Thickness(0, 10, 0, 20);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cancelBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "取消", FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
            HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 11, minHeight: 42);
        cancelBtn.Click += (_, _) => _confirmOverlay.Visibility = Visibility.Collapsed;

        var okBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "确认执行", FontWeight = FontWeights.Bold, Foreground = HubUiKit.Solid(Color.FromRgb(255, 228, 228)), HorizontalAlignment = HorizontalAlignment.Center },
            HubUiKit.DangerBgHover, HubUiKit.DangerBgPressed, HubUiKit.Solid(HubUiKit.DangerCoral).Color, HubUiKit.DangerCoral,
            cornerRadius: 11, minHeight: 42);
        okBtn.Click += (_, _) =>
        {
            _confirmOverlay.Visibility = Visibility.Collapsed;
            var act = _confirmAction;
            _confirmAction = null;
            act?.Invoke();
        };

        Grid.SetColumn(cancelBtn, 0);
        Grid.SetColumn(okBtn, 2);
        row.Children.Add(cancelBtn);
        row.Children.Add(okBtn);

        stack.Children.Add(_confirmTitle);
        stack.Children.Add(_confirmDesc);
        stack.Children.Add(row);
        dialog.Child = stack;
        _confirmOverlay.Child = dialog;
    }

    private void ShowConfirm(string title, string desc, Action onConfirm)
    {
        _confirmTitle.Text = title;
        _confirmDesc.Text = desc;
        _confirmAction = onConfirm;
        _confirmOverlay.Visibility = Visibility.Visible;
    }

    private void RebuildDeviceBar()
    {
        _deviceBar.Children.Clear();
        var list = _engine.GetNearbyPeersSnapshot();
        list.Insert(0, _engine.GetLocalDeviceSnapshot());

        if (!list.Any(d => d.DeviceId == _targetDeviceId))
            _targetDeviceId = list[0].DeviceId;

        foreach (var dev in list)
        {
            bool selected = dev.DeviceId == _targetDeviceId;
            bool isLocal = dev.DeviceId == _engine.DeviceId;
            string icon = dev.Platform is "ios" or "android" ? "\uE8EA" : "\uE7F4";
            string sub = isLocal ? "本机" : ProtocolJson.PlatformDisplayName(dev.Platform);

            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new TextBlock
            {
                Text = icon,
                FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 15,
                Foreground = HubUiKit.Solid(selected ? HubUiKit.AccentAmber : HubUiKit.InkSecondary),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = $"{dev.Alias} · {sub}",
                FontSize = 13,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = HubUiKit.Solid(selected ? HubUiKit.InkPrimary : HubUiKit.InkSecondary),
                VerticalAlignment = VerticalAlignment.Center
            });

            var pill = HubUiKit.CreateExactButton(
                content,
                normalBg: selected ? HubUiKit.AccentAmberSoft : HubUiKit.BgCard,
                hoverBg: selected ? Color.FromArgb(65, 233, 152, 83) : HubUiKit.BgCardHover,
                pressedBg: HubUiKit.BgCardPressed,
                borderColor: selected ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
                cornerRadius: 12,
                padding: new Thickness(14, 9, 14, 9),
                minHeight: 40,
                tooltip: isLocal ? "控制本机音频、屏幕与电源" : $"控制 {dev.Alias} ({dev.Ip})");
            pill.Margin = new Thickness(0, 0, 8, 0);
            var id = dev.DeviceId;
            pill.Click += async (_, _) =>
            {
                if (_targetDeviceId == id) return;
                var prev = _targetDeviceId;
                _targetDeviceId = id;
                _audioSnap = null;
                _displaySnap = null;
                if (!string.IsNullOrEmpty(prev)) _ = _engine.ReleaseLeaseAsync(prev);
                RebuildDeviceBar();
                RenderLoadingState();
                await RefreshActiveTabAsync(renewLease: true);
            };
            _deviceBar.Children.Add(pill);
        }

        var activeDev = list.FirstOrDefault(d => d.DeviceId == _targetDeviceId) ?? list[0];
        _targetSubtitle.Text = $"当前目标：{activeDev.Alias}（{ProtocolJson.PlatformDisplayName(activeDev.Platform)}） · 按需租约采集，关闭即释放";
    }

    private void RebuildTabs()
    {
        _tabBar.Children.Clear();
        AddTab("audio", "\uE767", "音频与混音", "主音量、静音、输出设备切换与分应用独立混音");
        AddTab("display", "\uE7F4", "屏幕与电源", "显示器亮度、息屏唤醒、防休眠、锁屏与延迟电源");
    }

    private void AddTab(string id, string glyph, string label, string tip)
    {
        bool active = _activeTab == id;
        var btn = HubUiKit.CreateExactButton(
            MakeIconLabel(glyph, label, active ? HubUiKit.AccentAmber : HubUiKit.InkSecondary, active ? HubUiKit.InkPrimary : HubUiKit.InkSecondary),
            normalBg: active ? HubUiKit.BgCardHover : Colors.Transparent,
            hoverBg: active ? HubUiKit.BgCardHover : Color.FromArgb(24, 255, 255, 255),
            pressedBg: HubUiKit.BgCardPressed,
            borderColor: active ? HubUiKit.AccentAmber : Colors.Transparent,
            cornerRadius: 10,
            padding: new Thickness(16, 9, 16, 9),
            minHeight: 40,
            tooltip: tip);
        btn.Margin = new Thickness(0, 0, 4, 0);
        btn.Click += async (_, _) =>
        {
            if (_activeTab == id) return;
            _activeTab = id;
            RebuildTabs();
            RenderLoadingState();
            await RefreshActiveTabAsync(renewLease: true);
        };
        _tabBar.Children.Add(btn);
    }

    private void RenderLoadingState()
    {
        _contentBody.Children.Clear();
        _contentBody.Children.Add(new TextBlock
        {
            Text = "正在读取目标设备状态…",
            FontSize = 14,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            Margin = new Thickness(6, 20, 6, 20)
        });
    }

    private async Task RefreshActiveTabAsync(bool renewLease)
    {
        if (!_isOpen || string.IsNullOrEmpty(_targetDeviceId)) return;
        var target = _targetDeviceId;
        var tab = _activeTab;

        if (renewLease)
            _ = _engine.RenewLeaseAsync(target, new[] { tab });

        // Skip clobbering slider UI while the user is actively dragging
        if (ProtocolJson.NowMillis() < _sliderLockUntilMs) return;

        if (tab == "audio")
        {
            var snap = await _engine.GetAudioSnapshotAsync(target);
            if (!_isOpen || _targetDeviceId != target || _activeTab != "audio") return;
            if (ProtocolJson.NowMillis() < _sliderLockUntilMs) return;
            _audioSnap = snap;
            RenderAudioTab(snap);
        }
        else
        {
            var snap = await _engine.GetDisplaySnapshotAsync(target);
            if (!_isOpen || _targetDeviceId != target || _activeTab != "display") return;
            if (ProtocolJson.NowMillis() < _sliderLockUntilMs) return;
            _displaySnap = snap;
            RenderDisplayTab(snap);
        }
    }

    private void RenderAudioTab(AudioSnapshot snap)
    {
        _contentBody.Children.Clear();
        _countdownTimer.Stop();

        if (!snap.Supported)
        {
            _contentBody.Children.Add(CreateInfoBanner(
                string.IsNullOrEmpty(snap.Error) ? snap.Note : snap.Error,
                isWarning: !snap.Ok));
            return;
        }

        if (!snap.Ok && !string.IsNullOrEmpty(snap.Error))
            _contentBody.Children.Add(CreateInfoBanner(snap.Error, isWarning: true));

        // 1. Master Volume Hero Card
        var masterCard = CreateSectionCard("系统主音量", "调节当前默认音频输出设备的总体音量或一键静音");
        var masterPanel = (StackPanel)masterCard.Child;

        var volRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });

        var muteBtn = HubUiKit.CreateExactButton(
            MakeIconLabel(snap.MasterMuted ? "\uE74F" : "\uE767", snap.MasterMuted ? "已静音" : "静音",
                snap.MasterMuted ? HubUiKit.DangerCoral : HubUiKit.AccentAmber),
            normalBg: snap.MasterMuted ? HubUiKit.DangerBg : HubUiKit.BgDeep,
            hoverBg: snap.MasterMuted ? HubUiKit.DangerBgHover : HubUiKit.BgCardHover,
            pressedBg: HubUiKit.BgCardPressed,
            borderColor: snap.MasterMuted ? HubUiKit.DangerCoral : HubUiKit.BorderSubtle,
            cornerRadius: 11, padding: new Thickness(12, 8, 12, 8), minHeight: 42,
            tooltip: snap.MasterMuted ? "点击恢复系统声音" : "点击静音系统主输出");
        muteBtn.Margin = new Thickness(0, 0, 14, 0);
        muteBtn.Click += async (_, _) =>
        {
            var next = await _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest
            {
                Action = "setMasterMute",
                Muted = !snap.MasterMuted
            });
            _audioSnap = next;
            RenderAudioTab(next);
        };

        var pctText = new TextBlock
        {
            Text = $"{(int)Math.Round(snap.MasterVolume * 100)}%",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = HubUiKit.Solid(snap.MasterMuted ? HubUiKit.InkMuted : HubUiKit.AccentAmber),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        var slider = HubUiKit.CreateTactileSlider(snap.MasterVolume, "拖动或点击轨道调节系统主音量");
        WireThrottledSlider(slider, "master", pctText, val =>
            _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest { Action = "setMasterVolume", Value = val }));

        Grid.SetColumn(muteBtn, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(pctText, 2);
        volRow.Children.Add(muteBtn);
        volRow.Children.Add(slider);
        volRow.Children.Add(pctText);
        masterPanel.Children.Add(volRow);
        _contentBody.Children.Add(masterCard);

        // 2. Output Devices Card
        if (snap.Devices.Count > 0)
        {
            var devCard = CreateSectionCard("音频输出设备", "点击任意设备立即切换目标电脑的默认声音输出（耳机 / 音箱 / 显示器）");
            var devPanel = (StackPanel)devCard.Child;
            var wrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var dev in snap.Devices)
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var ic = new TextBlock
                {
                    Text = dev.IsDefault ? "\uE73E" : "\uE7F5",
                    FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    FontSize = 15,
                    Foreground = HubUiKit.Solid(dev.IsDefault ? HubUiKit.AccentAmber : HubUiKit.InkSecondary),
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var nameBlock = new TextBlock
                {
                    Text = dev.Name,
                    FontSize = 13.5,
                    FontWeight = dev.IsDefault ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var badge = new TextBlock
                {
                    Text = dev.IsDefault ? "当前输出" : "点击切换",
                    FontSize = 11.5,
                    Foreground = HubUiKit.Solid(dev.IsDefault ? HubUiKit.AccentAmber : HubUiKit.InkMuted),
                    Margin = new Thickness(12, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(ic, 0); Grid.SetColumn(nameBlock, 1); Grid.SetColumn(badge, 2);
                row.Children.Add(ic); row.Children.Add(nameBlock); row.Children.Add(badge);

                var btn = HubUiKit.CreateExactButton(
                    row,
                    normalBg: dev.IsDefault ? HubUiKit.AccentAmberSoft : HubUiKit.BgDeep,
                    hoverBg: dev.IsDefault ? Color.FromArgb(65, 233, 152, 83) : HubUiKit.BgCardHover,
                    pressedBg: HubUiKit.BgCardPressed,
                    borderColor: dev.IsDefault ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
                    cornerRadius: 12, padding: new Thickness(14, 10, 14, 10), minHeight: 46,
                    tooltip: $"切换声音输出到：{dev.Name}");
                btn.Width = 370;
                btn.Margin = new Thickness(0, 0, 10, 10);
                var devId = dev.Id;
                btn.Click += async (_, _) =>
                {
                    var next = await _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest
                    {
                        Action = "setDefaultDevice",
                        DeviceId = devId
                    });
                    _audioSnap = next;
                    RenderAudioTab(next);
                    if (next.Ok) _onToast($"已切换输出设备：{dev.Name}");
                };
                wrap.Children.Add(btn);
            }
            devPanel.Children.Add(wrap);
            _contentBody.Children.Add(devCard);
        }

        // 3. Per-Application Audio Mixer Card
        var mixerSubtitle = !string.IsNullOrEmpty(snap.Note)
            ? snap.Note
            : "单独调节每个正在发声软件的音量与静音，互不干扰";
        var mixerCard = CreateSectionCard("分应用音量混音", mixerSubtitle);
        var mixerPanel = (StackPanel)mixerCard.Child;

        if (snap.Sessions.Count == 0)
        {
            mixerPanel.Children.Add(new TextBlock
            {
                Text = "当前没有可独立调节的应用音频会话。打开浏览器、音乐软件或视频播放器后会自动出现。",
                FontSize = 13,
                Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 2)
            });
        }
        else
        {
            foreach (var session in snap.Sessions)
            {
                var rowBorder = new Border
                {
                    Background = HubUiKit.Solid(HubUiKit.BgDeep),
                    BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, 8, 0, 0)
                };

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });

                var nameCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                nameCol.Children.Add(new TextBlock
                {
                    Text = session.Name,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                nameCol.Children.Add(new TextBlock
                {
                    Text = session.Muted ? "已单独静音" : (session.Active ? "正在发声" : "空闲会话"),
                    FontSize = 11,
                    Foreground = HubUiKit.Solid(session.Muted ? HubUiKit.DangerCoral : (session.Active ? HubUiKit.AccentSage : HubUiKit.InkMuted)),
                    Margin = new Thickness(0, 2, 0, 0)
                });

                var sMuteBtn = HubUiKit.CreateExactButton(
                    new TextBlock
                    {
                        Text = session.Muted ? "\uE74F" : "\uE767",
                        FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                        FontSize = 15,
                        Foreground = HubUiKit.Solid(session.Muted ? HubUiKit.DangerCoral : HubUiKit.InkPrimary),
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    normalBg: session.Muted ? HubUiKit.DangerBg : HubUiKit.BgCard,
                    hoverBg: session.Muted ? HubUiKit.DangerBgHover : HubUiKit.BgCardHover,
                    pressedBg: HubUiKit.BgCardPressed,
                    borderColor: session.Muted ? HubUiKit.DangerCoral : HubUiKit.BorderSubtle,
                    cornerRadius: 10, padding: new Thickness(0), minHeight: 40,
                    tooltip: session.Muted ? $"恢复「{session.Name}」声音" : $"单独静音「{session.Name}」");
                sMuteBtn.Width = 40;
                sMuteBtn.Margin = new Thickness(0, 0, 12, 0);
                var sid = session.Id;
                var curMuted = session.Muted;
                sMuteBtn.Click += async (_, _) =>
                {
                    var next = await _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest
                    {
                        Action = "setSessionMute",
                        SessionId = sid,
                        Muted = !curMuted
                    });
                    _audioSnap = next;
                    RenderAudioTab(next);
                };

                var sPct = new TextBlock
                {
                    Text = $"{(int)Math.Round(session.Volume * 100)}%",
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = HubUiKit.Solid(session.Muted ? HubUiKit.InkMuted : HubUiKit.InkPrimary),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var sSlider = HubUiKit.CreateTactileSlider(session.Volume, $"单独调节「{session.Name}」的音量");
                WireThrottledSlider(sSlider, "s:" + sid, sPct, val =>
                    _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest
                    {
                        Action = "setSessionVolume",
                        SessionId = sid,
                        Value = val
                    }));

                Grid.SetColumn(nameCol, 0); Grid.SetColumn(sMuteBtn, 1); Grid.SetColumn(sSlider, 2); Grid.SetColumn(sPct, 3);
                g.Children.Add(nameCol); g.Children.Add(sMuteBtn); g.Children.Add(sSlider); g.Children.Add(sPct);
                rowBorder.Child = g;
                mixerPanel.Children.Add(rowBorder);
            }
        }
        _contentBody.Children.Add(mixerCard);
    }

    private void RenderDisplayTab(DisplayPowerSnapshot snap)
    {
        _contentBody.Children.Clear();

        if (!snap.Supported)
        {
            _countdownTimer.Stop();
            _contentBody.Children.Add(CreateInfoBanner(
                string.IsNullOrEmpty(snap.Error) ? snap.Note : snap.Error,
                isWarning: !snap.Ok));
            return;
        }

        if (!snap.Ok && !string.IsNullOrEmpty(snap.Error))
            _contentBody.Children.Add(CreateInfoBanner(snap.Error, isWarning: true));

        // Active power countdown banner
        if (!string.IsNullOrEmpty(snap.PendingPowerAction) && snap.PendingPowerRemainingSec > 0)
        {
            _countdownTimer.Start();
            string label = snap.PendingPowerAction == "restart" ? "重启" : "关机";
            var cancelBtn = HubUiKit.CreateExactButton(
                new TextBlock
                {
                    Text = $"目标电脑将在 {snap.PendingPowerRemainingSec} 秒后{label} — 点击立即取消",
                    FontSize = 14.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = HubUiKit.Solid(Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                normalBg: Color.FromRgb(196, 62, 62),
                hoverBg: Color.FromRgb(220, 74, 74),
                pressedBg: Color.FromRgb(165, 48, 48),
                borderColor: HubUiKit.DangerCoral,
                cornerRadius: 14, padding: new Thickness(16, 13, 16, 13), minHeight: 48,
                tooltip: "立即终止倒计时，取消重启或关机");
            cancelBtn.Margin = new Thickness(0, 0, 0, 14);
            cancelBtn.Click += async (_, _) =>
            {
                var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "cancelPower" });
                _displaySnap = next;
                RenderDisplayTab(next);
                _onToast("已取消计划电源操作");
            };
            _contentBody.Children.Add(cancelBtn);
        }
        else
        {
            _countdownTimer.Stop();
        }

        // 1. Brightness Card
        var brightCard = CreateSectionCard("显示器亮度", string.IsNullOrEmpty(snap.Note) ? "按显示器独立调节屏幕背光亮度" : snap.Note);
        var brightPanel = (StackPanel)brightCard.Child;
        foreach (var disp in snap.Displays)
        {
            var rowBorder = new Border
            {
                Background = HubUiKit.Solid(HubUiKit.BgDeep),
                BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 8, 0, 0)
            };

            var stack = new StackPanel();
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameText = new TextBlock
            {
                Text = disp.IsPrimary ? $"{disp.Name}（主屏）" : disp.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = HubUiKit.Solid(HubUiKit.InkPrimary)
            };
            var pctText = new TextBlock
            {
                Text = disp.SupportsBrightness ? $"{(int)Math.Round(disp.Brightness * 100)}%" : "不支持软件调光",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = HubUiKit.Solid(disp.SupportsBrightness ? HubUiKit.AccentAmber : HubUiKit.InkMuted)
            };
            Grid.SetColumn(nameText, 0); Grid.SetColumn(pctText, 1);
            top.Children.Add(nameText); top.Children.Add(pctText);
            stack.Children.Add(top);

            if (disp.SupportsBrightness)
            {
                var bSlider = HubUiKit.CreateTactileSlider(disp.Brightness, $"调节「{disp.Name}」亮度");
                var did = disp.Id;
                WireThrottledSlider(bSlider, "d:" + did, pctText, val =>
                    _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest
                    {
                        Action = "setBrightness",
                        DisplayId = did,
                        Value = val
                    }));
                stack.Children.Add(bSlider);
            }
            else
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "若为外接显示器，请在显示器机身菜单中开启 DDC/CI 后点右上角刷新",
                    FontSize = 11.5,
                    Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }
            rowBorder.Child = stack;
            brightPanel.Children.Add(rowBorder);
        }
        _contentBody.Children.Add(brightCard);

        // 2. Safe Screen & Awake Controls
        var screenCard = CreateSectionCard("屏幕与防休眠", "即时控制屏幕开关、锁屏与防自动休眠，无数据丢失风险");
        var screenPanel = (StackPanel)screenCard.Child;
        var safeGrid = MakeTwoColumnGrid();

        var offBtn = HubUiKit.CreateActionTile("\uE708", "熄灭显示器", "立即关闭屏幕背光，移动鼠标或点唤醒可点亮");
        offBtn.Click += async (_, _) =>
        {
            var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "displayOff" });
            _displaySnap = next;
            _onToast(next.Ok ? "已发送息屏指令" : next.Error);
        };

        var wakeBtn = HubUiKit.CreateActionTile("\uE706", "唤醒屏幕", "立即点亮已熄灭的显示器");
        wakeBtn.Click += async (_, _) =>
        {
            var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "displayWake" });
            _displaySnap = next;
            _onToast(next.Ok ? "已唤醒显示器" : next.Error);
        };

        var awakeBtn = HubUiKit.CreateActionTile(
            "\uE799",
            snap.KeepAwake ? "防休眠常亮 · 已开启" : "防休眠常亮 · 已关闭",
            snap.KeepAwake ? "正在阻止自动息屏与休眠，点击恢复系统默认策略" : "开启后阻止自动息屏和睡眠，听歌/下载不中断",
            active: snap.KeepAwake);
        awakeBtn.Click += async (_, _) =>
        {
            var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest
            {
                Action = "setKeepAwake",
                Enabled = !snap.KeepAwake
            });
            _displaySnap = next;
            RenderDisplayTab(next);
            _onToast(next.KeepAwake ? "已开启防休眠常亮" : "已关闭防休眠常亮");
        };

        var lockBtn = HubUiKit.CreateActionTile("\uE72E", "锁定屏幕", "立即锁定电脑回到登录界面，保护桌面隐私");
        lockBtn.Click += async (_, _) =>
        {
            var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "lock" });
            _displaySnap = next;
            _onToast(next.Ok ? "已锁定屏幕" : next.Error);
        };

        PlaceInGrid(safeGrid, offBtn, 0, 0);
        PlaceInGrid(safeGrid, wakeBtn, 0, 1);
        PlaceInGrid(safeGrid, awakeBtn, 1, 0);
        PlaceInGrid(safeGrid, lockBtn, 1, 1);
        screenPanel.Children.Add(safeGrid);
        _contentBody.Children.Add(screenCard);

        // 3. Guarded Power Actions
        var powerSubtitle = snap.AllowRemotePower
            ? "高危操作均有二次确认；重启与关机默认保留 5 秒可随时撤回倒计时"
            : "目标电脑已在设置中关闭远程电源权限（仅本机允许执行）";
        var powerCard = CreateSectionCard("系统电源控制（高危操作）", powerSubtitle, dangerHeader: true);
        var powerPanel = (StackPanel)powerCard.Child;
        var powerGrid = MakeTwoColumnGrid();

        var sleepBtn = HubUiKit.CreateActionTile("\uE823", "立即睡眠", "让电脑进入低功耗睡眠状态，随时按键唤醒", danger: true);
        sleepBtn.Click += (_, _) => ShowConfirm(
            "确认让目标电脑进入睡眠？",
            "电脑将立即挂起进入低功耗睡眠模式，未断开的局域网连接会暂停。",
            async () =>
            {
                var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "sleep" });
                _displaySnap = next;
                RenderDisplayTab(next);
                _onToast(next.Ok ? "已发送睡眠指令" : next.Error);
            });

        var restartBtn = HubUiKit.CreateActionTile("\uE777", "5 秒延迟重启", "先倒计时 5 秒再重启，倒计时结束前可随时取消", danger: true);
        restartBtn.Click += (_, _) => ShowConfirm(
            "确认重启目标电脑？",
            "请确认未保存文档已处理完毕。确认后将进入 5 秒倒计时，期间点击顶部红色横幅可随时取消。",
            async () =>
            {
                var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "restart", DelaySec = 5 });
                _displaySnap = next;
                RenderDisplayTab(next);
            });

        var shutdownBtn = HubUiKit.CreateActionTile("\uE7E8", "5 秒延迟关机", "先倒计时 5 秒再关机，倒计时结束前可随时取消", danger: true);
        shutdownBtn.Click += (_, _) => ShowConfirm(
            "确认关闭目标电脑？",
            "关机后无法再通过局域网远程唤醒。确认后将进入 5 秒倒计时，期间可随时取消。",
            async () =>
            {
                var next = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "shutdown", DelaySec = 5 });
                _displaySnap = next;
                RenderDisplayTab(next);
            });

        PlaceInGrid(powerGrid, sleepBtn, 0, 0);
        PlaceInGrid(powerGrid, restartBtn, 0, 1);
        PlaceInGrid(powerGrid, shutdownBtn, 1, 0);
        powerPanel.Children.Add(powerGrid);
        _contentBody.Children.Add(powerCard);
    }

    private void TickPendingPowerCountdown()
    {
        if (!_isOpen || _activeTab != "display" || _displaySnap == null)
        {
            _countdownTimer.Stop();
            return;
        }
        if (_displaySnap.PendingPowerRemainingSec <= 1)
        {
            _displaySnap.PendingPowerAction = "";
            _displaySnap.PendingPowerRemainingSec = 0;
            _countdownTimer.Stop();
        }
        else
        {
            _displaySnap.PendingPowerRemainingSec -= 1;
        }
        RenderDisplayTab(_displaySnap);
    }

    private void WireThrottledSlider(Slider slider, string key, TextBlock readout, Func<double, Task> sendAsync)
    {
        bool dragging = false;
        slider.PreviewMouseLeftButtonDown += (_, _) =>
        {
            dragging = true;
            _sliderLockUntilMs = ProtocolJson.NowMillis() + 2000;
        };
        slider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            dragging = false;
            _sliderLockUntilMs = ProtocolJson.NowMillis() + 450;
            _ = sendAsync(slider.Value);
        };
        slider.ValueChanged += (_, e) =>
        {
            readout.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
            long now = ProtocolJson.NowMillis();
            if (dragging || slider.IsMouseCaptureWithin || slider.IsKeyboardFocused)
            {
                _sliderLockUntilMs = now + 450;
                if (_lastSliderKey != key || now - _lastSliderSentMs >= 45)
                {
                    _lastSliderKey = key;
                    _lastSliderSentMs = now;
                    _ = sendAsync(e.NewValue);
                }
            }
        };
    }

    private static Border CreateSectionCard(string title, string subtitle, bool dangerHeader = false)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = HubUiKit.Solid(dangerHeader ? Color.FromRgb(255, 200, 200) : HubUiKit.InkPrimary)
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 6)
        });

        return new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(dangerHeader ? Color.FromArgb(72, 240, 106, 106) : HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 15, 18, 16),
            Margin = new Thickness(0, 0, 0, 14),
            Child = stack
        };
    }

    private static Border CreateInfoBanner(string message, bool isWarning)
    {
        return new Border
        {
            Background = HubUiKit.Solid(isWarning ? HubUiKit.DangerBg : HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(isWarning ? HubUiKit.DangerCoral : HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, 14),
            Child = new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = HubUiKit.Solid(isWarning ? Color.FromRgb(255, 214, 214) : HubUiKit.InkSecondary),
                TextWrapping = TextWrapping.Wrap
            }
        };
    }

    private static Grid MakeTwoColumnGrid()
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        return g;
    }

    private static void PlaceInGrid(Grid grid, UIElement el, int row, int col)
    {
        Grid.SetRow(el, row * 2);
        Grid.SetColumn(el, col * 2);
        grid.Children.Add(el);
    }

    private static StackPanel MakeIconLabel(string glyph, string text, Color? iconColor = null, Color? textColor = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        sp.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = HubUiKit.Solid(iconColor ?? HubUiKit.InkPrimary),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        sp.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = HubUiKit.Solid(textColor ?? HubUiKit.InkPrimary),
            VerticalAlignment = VerticalAlignment.Center
        });
        return sp;
    }
}
