using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using LanMediaController.Models;
using LanMediaController.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;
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

    [ThreadStatic]
    private static ControlTemplate? _tactileSliderTemplate;

    private static ControlTemplate GetTactileSliderTemplate()
    {
        return _tactileSliderTemplate ??= (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             TargetType="Slider">
                <Grid VerticalAlignment="Center" Background="Transparent" Height="36">
                    <Border Height="6" CornerRadius="3" Background="#34FFFFFF" VerticalAlignment="Center"/>
                    <Track x:Name="PART_Track">
                        <Track.DecreaseRepeatButton>
                            <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType="RepeatButton">
                                        <Grid Background="Transparent" Height="34">
                                            <Border Height="6" CornerRadius="3,0,0,3" Background="#E99853" VerticalAlignment="Center"/>
                                        </Grid>
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.DecreaseRepeatButton>
                        <Track.IncreaseRepeatButton>
                            <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
                                <RepeatButton.Template>
                                    <ControlTemplate TargetType="RepeatButton">
                                        <Border Background="Transparent" Height="34"/>
                                    </ControlTemplate>
                                </RepeatButton.Template>
                            </RepeatButton>
                        </Track.IncreaseRepeatButton>
                        <Track.Thumb>
                            <Thumb Width="20" Height="20" Cursor="Hand">
                                <Thumb.Template>
                                    <ControlTemplate TargetType="Thumb">
                                        <Border x:Name="Dot" Width="18" Height="18" CornerRadius="9"
                                                Background="#F8FAFF" BorderBrush="#E99853" BorderThickness="2.5"/>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property="IsMouseOver" Value="True">
                                                <Setter TargetName="Dot" Property="Width" Value="20"/>
                                                <Setter TargetName="Dot" Property="Height" Value="20"/>
                                                <Setter TargetName="Dot" Property="CornerRadius" Value="10"/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </Thumb.Template>
                            </Thumb>
                        </Track.Thumb>
                    </Track>
                </Grid>
            </ControlTemplate>
            """);
    }

    /// <summary>
    /// Creates a tactile, non-sticky slider with click-anywhere jump (`IsMoveToPointEnabled`) and generous 36px hit height.
    /// </summary>
    public static Slider CreateTactileSlider(double value = 0.5, string? tooltip = null)
    {
        return new Slider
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
            ToolTip = tooltip,
            Template = GetTactileSliderTemplate()
        };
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

    private readonly DispatcherTimer _leaseRefreshTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _countdownTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _searchDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(260) };

    private string _targetDeviceId = "";
    private string _activeTab = "audio"; // "audio" | "processes" | "display"
    private bool _isOpen;
    private AudioSnapshot? _audioSnap;
    private DisplayPowerSnapshot? _displaySnap;
    private ProcessSnapshot? _processSnap;
    private long _lastProcessRev;
    private string _procSort = "cpu";
    private string _procQuery = "";
    private bool _procAppsOnly;
    private bool _showLaunchDrawer;

    // Persistent Task Manager containers so typing in search box never loses focus during 2.5s refreshes
    private StackPanel? _procRoot;
    private Border? _procErrorBanner;
    private Grid? _procMetricsGrid;
    private TextBox? _procSearchBox;
    private TextBlock? _procSearchPlaceholder;
    private StackPanel? _procFilterRow;
    private Border? _procLaunchCard;
    private StackPanel? _procListPanel;
    private TextBlock? _procListSummary;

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
        _searchDebounceTimer.Tick += async (_, _) =>
        {
            _searchDebounceTimer.Stop();
            _lastProcessRev = 0;
            await RefreshActiveTabAsync(renewLease: true);
        };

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
        _searchDebounceTimer.Stop();
        _lastProcessRev = 0;
        _processSnap = null;
        _procRoot = null;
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
                _processSnap = null;
                _lastProcessRev = 0;
                _procRoot = null;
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
        AddTab("processes", "\uE9D9", "任务管理", "CPU / 内存 / 网络 / 磁盘实时监控、进程管理与安全启动应用");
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
            _lastProcessRev = 0;
            _procRoot = null;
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
        else if (tab == "processes")
        {
            var snap = await _engine.GetProcessSnapshotAsync(target, _lastProcessRev, _procSort, _procQuery, _procAppsOnly, 80);
            if (!_isOpen || _targetDeviceId != target || _activeTab != "processes") return;
            if (snap.Unchanged && _processSnap != null)
            {
                _processSnap.Metrics = snap.Metrics;
                UpdateProcessMetricsOnly(_processSnap);
                return;
            }
            _processSnap = snap;
            _lastProcessRev = snap.Rev;
            RenderProcessesTab(snap);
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
        _procRoot = null;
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
        _procRoot = null;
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

    // ==================== Task Manager Tab (Zero Focus Loss + Incremental Updates) ====================

    private void RenderProcessesTab(ProcessSnapshot snap)
    {
        _countdownTimer.Stop();

        if (!snap.Supported)
        {
            _procRoot = null;
            _contentBody.Children.Clear();
            _contentBody.Children.Add(CreateInfoBanner(
                string.IsNullOrEmpty(snap.Error) ? snap.Note : snap.Error,
                isWarning: !snap.Ok));
            return;
        }

        if (_procRoot == null)
        {
            _contentBody.Children.Clear();
            _procRoot = BuildProcessTabShell();
            _contentBody.Children.Add(_procRoot);
        }

        if (_procErrorBanner != null)
        {
            if (!snap.Ok && !string.IsNullOrEmpty(snap.Error))
            {
                _procErrorBanner.Child = new TextBlock
                {
                    Text = snap.Error,
                    FontSize = 13,
                    Foreground = HubUiKit.Solid(Color.FromRgb(255, 214, 214)),
                    TextWrapping = TextWrapping.Wrap
                };
                _procErrorBanner.Visibility = Visibility.Visible;
            }
            else if (!snap.AllowRemoteProcess && _targetDeviceId != _engine.DeviceId)
            {
                _procErrorBanner.Child = new TextBlock
                {
                    Text = "只读模式：目标电脑已在设置中关闭远程结束进程与启动应用权限（仍可查看实时监控）。",
                    FontSize = 12.5,
                    Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
                    TextWrapping = TextWrapping.Wrap
                };
                _procErrorBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _procErrorBanner.Visibility = Visibility.Collapsed;
            }
        }

        UpdateProcessMetricsOnly(snap);
        RebuildProcessFilterRow(snap.Apps.Count);
        RebuildLaunchDrawer(snap);
        RebuildProcessRows(snap);
    }

    private StackPanel BuildProcessTabShell()
    {
        var root = new StackPanel();

        _procErrorBanner = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.DangerBg),
            BorderBrush = HubUiKit.Solid(HubUiKit.DangerCoral),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 11, 16, 11),
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed
        };
        root.Children.Add(_procErrorBanner);

        // 4-column live telemetry card strip
        _procMetricsGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        for (int i = 0; i < 4; i++)
        {
            _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3) _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        }
        root.Children.Add(_procMetricsGrid);

        // Persistent Search + Sort + Filter + Quick Launch Toolbar
        var toolbarCard = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var tbStack = new StackPanel();

        var searchWrap = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 0, 10, 0),
            Height = 42,
            Margin = new Thickness(0, 0, 0, 10)
        };
        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchIcon = new TextBlock
        {
            Text = "\uE721",
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0)
        };

        var inputHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        _procSearchPlaceholder = new TextBlock
        {
            Text = "搜索进程名称或 PID（如 chrome / qqmusic / 1234）",
            FontSize = 13,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(_procQuery) ? Visibility.Visible : Visibility.Collapsed
        };
        _procSearchBox = new TextBox
        {
            Text = _procQuery,
            FontSize = 13.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
            CaretBrush = HubUiKit.Solid(HubUiKit.AccentAmber),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "按名称或进程号过滤实时任务列表"
        };
        _procSearchBox.TextChanged += (_, _) =>
        {
            _procQuery = _procSearchBox.Text.Trim();
            if (_procSearchPlaceholder != null)
                _procSearchPlaceholder.Visibility = string.IsNullOrEmpty(_procQuery) ? Visibility.Visible : Visibility.Collapsed;
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        };
        inputHost.Children.Add(_procSearchPlaceholder);
        inputHost.Children.Add(_procSearchBox);

        var clearBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "清空", FontSize = 12, Foreground = HubUiKit.Solid(HubUiKit.InkSecondary), HorizontalAlignment = HorizontalAlignment.Center },
            Colors.Transparent, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, Colors.Transparent,
            cornerRadius: 8, padding: new Thickness(10, 4, 10, 4), minHeight: 30, tooltip: "清空搜索关键词");
        clearBtn.Click += async (_, _) =>
        {
            if (_procSearchBox != null) _procSearchBox.Text = "";
            _procQuery = "";
            _lastProcessRev = 0;
            await RefreshActiveTabAsync(renewLease: true);
        };

        Grid.SetColumn(searchIcon, 0);
        Grid.SetColumn(inputHost, 1);
        Grid.SetColumn(clearBtn, 2);
        searchGrid.Children.Add(searchIcon);
        searchGrid.Children.Add(inputHost);
        searchGrid.Children.Add(clearBtn);
        searchWrap.Child = searchGrid;
        tbStack.Children.Add(searchWrap);

        _procFilterRow = new StackPanel { Orientation = Orientation.Horizontal };
        tbStack.Children.Add(_procFilterRow);
        toolbarCard.Child = tbStack;
        root.Children.Add(toolbarCard);

        // Expandable Safe App Launcher Card
        _procLaunchCard = CreateSectionCard("快速启动应用", "仅列出目标电脑本机白名单内应用，点击即在目标电脑桌面打开");
        _procLaunchCard.Visibility = _showLaunchDrawer ? Visibility.Visible : Visibility.Collapsed;
        root.Children.Add(_procLaunchCard);

        // Process List Card
        var listCard = CreateSectionCard("运行中进程", "按需增量采样（默认 Top 80），「关闭」温和退出，「强杀」将弹出二次确认");
        var listCardStack = (StackPanel)listCard.Child;
        _procListSummary = new TextBlock
        {
            FontSize = 11.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            Margin = new Thickness(0, 0, 0, 8)
        };
        listCardStack.Children.Add(_procListSummary);

        // Column header
        var colHeader = new Grid { Margin = new Thickness(12, 2, 12, 6) };
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(206) });
        AddHeaderCol(colHeader, "进程名称与 PID", 0, HorizontalAlignment.Left);
        AddHeaderCol(colHeader, "CPU", 1, HorizontalAlignment.Right);
        AddHeaderCol(colHeader, "内存", 2, HorizontalAlignment.Right);
        AddHeaderCol(colHeader, "安全操控", 3, HorizontalAlignment.Right);
        listCardStack.Children.Add(colHeader);

        _procListPanel = new StackPanel();
        listCardStack.Children.Add(_procListPanel);
        root.Children.Add(listCard);

        return root;
    }

    private void UpdateProcessMetricsOnly(ProcessSnapshot snap)
    {
        if (_procMetricsGrid == null) return;
        _procMetricsGrid.Children.Clear();

        var m = snap.Metrics ?? new SystemMetrics();
        double memPct = m.MemTotalMb > 0 ? Math.Clamp((double)m.MemUsedMb / m.MemTotalMb * 100.0, 0, 100) : 0;
        var cpuTint = m.CpuPct >= 80 ? HubUiKit.DangerCoral : (m.CpuPct >= 50 ? HubUiKit.AccentAmber : HubUiKit.AccentSage);
        var memTint = memPct >= 85 ? HubUiKit.DangerCoral : (memPct >= 65 ? HubUiKit.AccentAmber : HubUiKit.AccentSage);

        var c0 = CreateMetricCard("处理器 CPU", $"{m.CpuPct:F1}%", $"共 {m.ProcessCount} 个进程", m.CpuPct / 100.0, cpuTint);
        var c1 = CreateMetricCard("内存 RAM", $"{memPct:F0}%", $"{m.MemUsedMb / 1024.0:F1} / {m.MemTotalMb / 1024.0:F1} GB", memPct / 100.0, memTint);
        var c2 = CreateMetricCard("网络流量", $"↓ {FormatRate(m.NetRxKbps)}", $"↑ {FormatRate(m.NetTxKbps)}", null, HubUiKit.AccentAmber);
        var c3 = CreateMetricCard("磁盘读写", $"读 {FormatRate(m.DiskReadKbps)}", $"写 {FormatRate(m.DiskWriteKbps)}", null, HubUiKit.AccentSage);

        Grid.SetColumn(c0, 0);
        Grid.SetColumn(c1, 2);
        Grid.SetColumn(c2, 4);
        Grid.SetColumn(c3, 6);
        _procMetricsGrid.Children.Add(c0);
        _procMetricsGrid.Children.Add(c1);
        _procMetricsGrid.Children.Add(c2);
        _procMetricsGrid.Children.Add(c3);
    }

    private void RebuildProcessFilterRow(int appCount)
    {
        if (_procFilterRow == null) return;
        _procFilterRow.Children.Clear();

        void AddSortPill(string sortKey, string label, string tip)
        {
            bool on = _procSort == sortKey;
            var btn = HubUiKit.CreateExactButton(
                new TextBlock
                {
                    Text = label,
                    FontSize = 12.5,
                    FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = HubUiKit.Solid(on ? HubUiKit.AccentAmber : HubUiKit.InkSecondary)
                },
                normalBg: on ? HubUiKit.AccentAmberSoft : HubUiKit.BgDeep,
                hoverBg: HubUiKit.BgCardHover,
                pressedBg: HubUiKit.BgCardPressed,
                borderColor: on ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
                cornerRadius: 10, padding: new Thickness(12, 7, 12, 7), minHeight: 38, tooltip: tip);
            btn.Margin = new Thickness(0, 0, 8, 0);
            btn.Click += async (_, _) =>
            {
                if (_procSort == sortKey) return;
                _procSort = sortKey;
                _lastProcessRev = 0;
                await RefreshActiveTabAsync(renewLease: true);
            };
            _procFilterRow.Children.Add(btn);
        }

        AddSortPill("cpu", "按 CPU 排序", "优先显示占用处理器最高的进程");
        AddSortPill("mem", "按内存排序", "优先显示占用内存最高的进程");
        AddSortPill("name", "按名称排序", "按应用或进程名称字母顺序排列");

        var appsFilterBtn = HubUiKit.CreateExactButton(
            new TextBlock
            {
                Text = _procAppsOnly ? "仅看桌面应用 · 已开" : "仅看桌面应用",
                FontSize = 12.5,
                FontWeight = _procAppsOnly ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = HubUiKit.Solid(_procAppsOnly ? HubUiKit.AccentSage : HubUiKit.InkSecondary)
            },
            normalBg: _procAppsOnly ? Color.FromArgb(40, 143, 207, 179) : HubUiKit.BgDeep,
            hoverBg: HubUiKit.BgCardHover,
            pressedBg: HubUiKit.BgCardPressed,
            borderColor: _procAppsOnly ? HubUiKit.AccentSage : HubUiKit.BorderSubtle,
            cornerRadius: 10, padding: new Thickness(12, 7, 12, 7), minHeight: 38,
            tooltip: "只显示带有可见桌面窗口的前台应用，隐藏系统后台服务");
        appsFilterBtn.Margin = new Thickness(0, 0, 8, 0);
        appsFilterBtn.Click += async (_, _) =>
        {
            _procAppsOnly = !_procAppsOnly;
            _lastProcessRev = 0;
            await RefreshActiveTabAsync(renewLease: true);
        };
        _procFilterRow.Children.Add(appsFilterBtn);

        var launchToggle = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE710", _showLaunchDrawer ? $"收起应用启动 ({appCount})" : $"启动应用 ({appCount})",
                HubUiKit.AccentAmber, HubUiKit.InkPrimary),
            normalBg: _showLaunchDrawer ? HubUiKit.AccentAmberSoft : HubUiKit.BgDeep,
            hoverBg: HubUiKit.BgCardHover,
            pressedBg: HubUiKit.BgCardPressed,
            borderColor: _showLaunchDrawer ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
            cornerRadius: 10, padding: new Thickness(12, 7, 12, 7), minHeight: 38,
            tooltip: "展开目标电脑白名单应用列表，一键远程启动");
        launchToggle.Click += (_, _) =>
        {
            _showLaunchDrawer = !_showLaunchDrawer;
            if (_procLaunchCard != null)
                _procLaunchCard.Visibility = _showLaunchDrawer ? Visibility.Visible : Visibility.Collapsed;
            RebuildProcessFilterRow(_processSnap?.Apps.Count ?? appCount);
        };
        _procFilterRow.Children.Add(launchToggle);
    }

    private void RebuildLaunchDrawer(ProcessSnapshot snap)
    {
        if (_procLaunchCard == null) return;
        _procLaunchCard.Visibility = _showLaunchDrawer ? Visibility.Visible : Visibility.Collapsed;
        if (!_showLaunchDrawer) return;

        var stack = (StackPanel)_procLaunchCard.Child;
        while (stack.Children.Count > 2) stack.Children.RemoveAt(2);

        if (snap.Apps.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = "目标电脑未发现可远程启动的桌面应用。",
                FontSize = 12.5,
                Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
                Margin = new Thickness(0, 6, 0, 0)
            });
            return;
        }

        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var app in snap.Apps)
        {
            var tile = HubUiKit.CreateActionTile("\uE768", app.Name, app.Subtitle, active: false, danger: false, tooltip: $"在目标电脑启动：{app.Name}");
            tile.Width = 242;
            tile.Margin = new Thickness(0, 0, 10, 10);
            var appId = app.Id;
            var appName = app.Name;
            tile.Click += async (_, _) =>
            {
                var next = await _engine.SendProcessActionAsync(_targetDeviceId, new ProcessActionRequest { Action = "launch", AppId = appId });
                _processSnap = next;
                _lastProcessRev = next.Rev;
                RenderProcessesTab(next);
                _onToast(next.Ok ? $"已启动「{appName}」" : next.Error);
            };
            wrap.Children.Add(tile);
        }
        stack.Children.Add(wrap);
    }

    private void RebuildProcessRows(ProcessSnapshot snap)
    {
        if (_procListPanel == null) return;
        _procListPanel.Children.Clear();

        if (_procListSummary != null)
        {
            var filterNote = _procAppsOnly ? "仅桌面应用" : "全部进程";
            var searchNote = string.IsNullOrEmpty(_procQuery) ? "" : $" · 关键词「{_procQuery}」";
            _procListSummary.Text = $"已显示 {snap.Processes.Count} / 共 {snap.Metrics.ProcessCount} 个进程（{filterNote}{searchNote}） · {snap.Note}";
        }

        if (snap.Processes.Count == 0)
        {
            _procListPanel.Children.Add(new TextBlock
            {
                Text = "没有匹配当前筛选条件的进程，请清空搜索词或关闭「仅看桌面应用」。",
                FontSize = 13,
                Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
                Margin = new Thickness(8, 14, 8, 10)
            });
            return;
        }

        bool canControl = snap.AllowRemoteProcess || _targetDeviceId == _engine.DeviceId;

        foreach (var proc in snap.Processes)
        {
            var rowBorder = new Border
            {
                Background = HubUiKit.Solid(HubUiKit.BgDeep),
                BorderBrush = HubUiKit.Solid(proc.HasWindow ? Color.FromArgb(62, 233, 152, 83) : HubUiKit.BorderSubtle),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 7)
            };

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(206) });

            // Column 0: Name + Tag + PID/Threads
            var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var titleLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleLine.Children.Add(new TextBlock
            {
                Text = proc.Name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 260,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (proc.HasWindow)
                titleLine.Children.Add(CreateTagBadge("桌面应用", HubUiKit.AccentAmber, HubUiKit.AccentAmberSoft));
            else if (proc.IsProtected)
                titleLine.Children.Add(CreateTagBadge("系统保护", HubUiKit.AccentSage, Color.FromArgb(34, 143, 207, 179)));

            nameStack.Children.Add(titleLine);
            nameStack.Children.Add(new TextBlock
            {
                Text = $"PID {proc.Pid} · {proc.Threads} 线程",
                FontSize = 11,
                Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
                Margin = new Thickness(0, 2, 0, 0)
            });

            // Column 1: CPU %
            var cpuColor = proc.CpuPct >= 40 ? HubUiKit.DangerCoral : (proc.CpuPct >= 10 ? HubUiKit.AccentAmber : HubUiKit.InkSecondary);
            var cpuText = new TextBlock
            {
                Text = $"{proc.CpuPct:F1}%",
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 13,
                FontWeight = proc.CpuPct >= 10 ? FontWeights.Bold : FontWeights.Normal,
                Foreground = HubUiKit.Solid(cpuColor),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Column 2: Memory MB
            var memText = new TextBlock
            {
                Text = FormatMemory(proc.MemMb),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 13,
                Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Column 3: Exact-bound Action Buttons
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            int pid = proc.Pid;
            string pname = proc.Name;

            if (proc.CanFocus && canControl)
            {
                var focusBtn = HubUiKit.CreateExactButton(
                    new TextBlock { Text = "置顶", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.InkPrimary), HorizontalAlignment = HorizontalAlignment.Center },
                    HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
                    cornerRadius: 9, padding: new Thickness(10, 5, 10, 5), minHeight: 34,
                    tooltip: $"将「{pname}」窗口切到目标电脑最前");
                focusBtn.Margin = new Thickness(0, 0, 6, 0);
                focusBtn.Click += async (_, _) =>
                {
                    var next = await _engine.SendProcessActionAsync(_targetDeviceId, new ProcessActionRequest { Action = "focus", Pid = pid });
                    _onToast(next.Ok ? $"已置顶「{pname}」" : next.Error);
                };
                actions.Children.Add(focusBtn);
            }

            if (proc.IsProtected)
            {
                var shield = new Border
                {
                    Background = HubUiKit.Solid(Color.FromArgb(24, 143, 207, 179)),
                    BorderBrush = HubUiKit.Solid(Color.FromArgb(70, 143, 207, 179)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(10, 6, 10, 6),
                    ToolTip = "系统核心进程或声屿自身，禁止远程结束以保护系统稳定",
                    Child = new TextBlock
                    {
                        Text = "禁止结束",
                        FontSize = 11.5,
                        Foreground = HubUiKit.Solid(HubUiKit.AccentSage)
                    }
                };
                actions.Children.Add(shield);
            }
            else if (canControl)
            {
                if (proc.HasWindow)
                {
                    var closeBtn = HubUiKit.CreateExactButton(
                        new TextBlock { Text = "关闭", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.InkPrimary), HorizontalAlignment = HorizontalAlignment.Center },
                        HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
                        cornerRadius: 9, padding: new Thickness(10, 5, 10, 5), minHeight: 34,
                        tooltip: $"温和关闭「{pname}」（允许程序提示保存未保存内容）");
                    closeBtn.Margin = new Thickness(0, 0, 6, 0);
                    closeBtn.Click += async (_, _) =>
                    {
                        var next = await _engine.SendProcessActionAsync(_targetDeviceId, new ProcessActionRequest { Action = "close", Pid = pid });
                        _processSnap = next;
                        _lastProcessRev = next.Rev;
                        RenderProcessesTab(next);
                        _onToast(next.Ok ? $"已发送温和关闭：「{pname}」" : next.Error);
                    };
                    actions.Children.Add(closeBtn);
                }

                var killBtn = HubUiKit.CreateExactButton(
                    new TextBlock { Text = "强杀", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = HubUiKit.Solid(Color.FromRgb(255, 214, 214)), HorizontalAlignment = HorizontalAlignment.Center },
                    HubUiKit.DangerBg, HubUiKit.DangerBgHover, HubUiKit.DangerBgPressed, Color.FromArgb(110, 240, 106, 106),
                    cornerRadius: 9, padding: new Thickness(10, 5, 10, 5), minHeight: 34,
                    tooltip: $"强制结束进程「{pname}」(PID {pid})，会弹出二次确认");
                killBtn.Click += (_, _) => ShowConfirm(
                    $"确认强制结束「{pname}」？",
                    $"进程 PID：{pid}。强杀会立即终止该程序，未保存的数据将会丢失。若只是想正常退出，建议优先使用「关闭」。",
                    async () =>
                    {
                        var next = await _engine.SendProcessActionAsync(_targetDeviceId, new ProcessActionRequest { Action = "kill", Pid = pid });
                        _processSnap = next;
                        _lastProcessRev = next.Rev;
                        RenderProcessesTab(next);
                        _onToast(next.Ok ? $"已强制结束「{pname}」" : next.Error);
                    });
                actions.Children.Add(killBtn);
            }

            Grid.SetColumn(nameStack, 0);
            Grid.SetColumn(cpuText, 1);
            Grid.SetColumn(memText, 2);
            Grid.SetColumn(actions, 3);
            g.Children.Add(nameStack);
            g.Children.Add(cpuText);
            g.Children.Add(memText);
            g.Children.Add(actions);
            rowBorder.Child = g;
            _procListPanel.Children.Add(rowBorder);
        }
    }

    private static Border CreateMetricCard(string label, string primary, string sub, double? fraction, Color tint)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary)
        });
        stack.Children.Add(new TextBlock
        {
            Text = primary,
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Foreground = HubUiKit.Solid(tint),
            Margin = new Thickness(0, 4, 0, 2)
        });
        stack.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = 11.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (fraction.HasValue)
        {
            var barBg = new Border
            {
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Background = HubUiKit.Solid(Color.FromArgb(40, 255, 255, 255)),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var fillGrid = new Grid();
            double f = Math.Clamp(fraction.Value, 0.0, 1.0);
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, f), GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, 1.0 - f), GridUnitType.Star) });
            var barFill = new Border { CornerRadius = new CornerRadius(2.5), Background = HubUiKit.Solid(tint) };
            Grid.SetColumn(barFill, 0);
            fillGrid.Children.Add(barFill);
            barBg.Child = fillGrid;
            stack.Children.Add(barBg);
        }

        return new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 12, 14, 12),
            Child = stack
        };
    }

    private static Border CreateTagBadge(string text, Color fg, Color bg) => new()
    {
        Background = HubUiKit.Solid(bg),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(6, 2, 6, 2),
        Margin = new Thickness(7, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(fg) }
    };

    private static void AddHeaderCol(Grid g, string text, int col, HorizontalAlignment align)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            HorizontalAlignment = align
        };
        Grid.SetColumn(tb, col);
        g.Children.Add(tb);
    }

    private static string FormatMemory(double mb) => mb >= 1024 ? $"{mb / 1024.0:F2} GB" : $"{mb:F0} MB";

    private static string FormatRate(double kbps) => kbps >= 1024 ? $"{kbps / 1024.0:F1} MB/s" : $"{kbps:F0} KB/s";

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
