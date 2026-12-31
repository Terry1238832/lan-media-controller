using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using WpfImage = System.Windows.Controls.Image;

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
    private string _activeTab = "audio"; // "audio" | "processes" | "display" | "tools"
    private bool _isOpen;
    private AudioSnapshot? _audioSnap;
    private DisplayPowerSnapshot? _displaySnap;
    private ProcessSnapshot? _processSnap;
    private ToolsSnapshot? _toolsSnap;
    private long _lastProcessRev;
    private string _procSort = "cpu";
    private string _procQuery = "";
    private bool _procAppsOnly;
    private bool _showLaunchDrawer;
    private bool _uploadingFile;

    // Persistent Task Manager containers so typing in search box never loses focus during 2.5s refreshes
    private StackPanel? _procRoot;
    private Border? _procErrorBanner;
    private Grid? _procMetricsGrid;
    private TextBox? _procSearchBox;
    private TextBlock? _procSearchPlaceholder;
    private WrapPanel? _procFilterRow;
    private Border? _procLaunchCard;
    private StackPanel? _procListPanel;
    private TextBlock? _procListSummary;
    private string _renderedProcFilterKey = "";
    private string _renderedLaunchKey = "";
    private long _renderedProcRev = -1;
    private string _renderedProcQueryKey = "";

    // In-place Audio & Display update bindings (zero destructive DOM clears on steady 2.5s/1s polls)
    private string _audioStructureKey = "";
    private Slider? _audioMasterSlider;
    private TextBlock? _audioMasterPct;
    private readonly Dictionary<string, (Slider slider, TextBlock pct)> _audioSessionBindings = new(StringComparer.OrdinalIgnoreCase);

    private string _displayStructureKey = "";
    private TextBlock? _displayCountdownText;
    private readonly Dictionary<string, (Slider slider, TextBlock pct)> _displayBrightnessBindings = new(StringComparer.OrdinalIgnoreCase);

    internal int AudioRebuildCount { get; private set; }
    internal int DisplayRebuildCount { get; private set; }
    internal int ScreenToolbarRebuildCount { get; private set; }
    internal TextBox? SearchInputBox => _procSearchBox;
    internal TextBox? ToolsClipInputBox => _toolsClipInput;
    internal TextBox? ToolsUrlInputBox => _toolsUrlInput;
    internal TextBox? ScreenTextInputBox => _screenTextInput;
    internal bool ForceRemoteCaptureForTest { get; set; }
    internal bool IsCapturingRemoteInput =>
        _isOpen && _activeTab == "screen" && (ForceRemoteCaptureForTest || (_screenClient.IsConnected && _screenCanvasFrame?.IsKeyboardFocusWithin == true));

    // Persistent Tools containers so typing a URL or clipboard note never loses focus
    private StackPanel? _toolsRoot;
    private Border? _toolsErrorBanner;
    private TextBlock? _toolsClipPreview;
    private TextBlock? _toolsAutoSyncNote;
    private Button? _toolsAutoSyncBtn;
    private TextBox? _toolsClipInput;
    private TextBox? _toolsUrlInput;
    private TextBlock? _toolsFileStatus;
    private StackPanel? _toolsRecentFilesPanel;
    private Grid? _toolsActionsGrid;

    // On-demand Remote Desktop stream client & persistent canvas
    private readonly ScreenStreamClient _screenClient = new();
    private StackPanel? _screenRoot;
    private Border? _screenStatusBanner;
    private WrapPanel? _screenControlRow;
    private WrapPanel? _screenDisplayRow;
    private TextBlock? _screenStatsLabel;
    private Border? _screenCanvasFrame;
    private WpfImage? _screenImage;
    private TextBlock? _screenPlaceholder;
    private TextBox? _screenTextInput;
    private int _screenDisplayIdx;
    private int _screenPresetIdx = 1; // 0=流畅(960/15/62), 1=均衡(1280/24/72), 2=清晰(1600/30/80)
    private long _lastMouseMoveSentMs;
    private string _screenLastError = "";
    private MouseButton? _pressedCanvasButton;
    private double _lastCanvasNormX = 0.5;
    private double _lastCanvasNormY = 0.5;

    private string _lastSliderKey = "";
    private long _lastSliderSentMs;
    private long _sliderLockUntilMs;
    private bool _suppressSliderEvents;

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

        WireScreenClientEvents();
        Content = BuildLayout();
    }

    public async void Open(string? preferredDeviceId = null, string? tab = null)
    {
        _isOpen = true;
        if (!string.IsNullOrWhiteSpace(preferredDeviceId)) _targetDeviceId = preferredDeviceId;
        if (string.IsNullOrWhiteSpace(_targetDeviceId)) _targetDeviceId = _engine.DeviceId;
        if (!string.IsNullOrWhiteSpace(tab)) _activeTab = tab;

        _confirmOverlay.Visibility = Visibility.Collapsed;
        ResetTabCaches();
        RebuildDeviceBar();
        RebuildTabs();
        if (_activeTab == "screen")
        {
            RenderScreenTab();
        }
        else
        {
            RenderLoadingState();
        }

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
        _toolsSnap = null;
        ResetTabCaches();
        _screenClient.Disconnect(silent: true);
        _confirmOverlay.Visibility = Visibility.Collapsed;
        var prev = _targetDeviceId;
        if (!string.IsNullOrEmpty(prev))
            _ = _engine.ReleaseLeaseAsync(prev);
        _onClose();
    }

    private void ResetTabCaches()
    {
        _procRoot = null;
        _toolsRoot = null;
        _screenRoot = null;
        _audioStructureKey = "";
        _audioMasterSlider = null;
        _audioMasterPct = null;
        _audioSessionBindings.Clear();
        _displayStructureKey = "";
        _displayCountdownText = null;
        _displayBrightnessBindings.Clear();
        _renderedProcFilterKey = "";
        _renderedLaunchKey = "";
        _renderedProcRev = -1;
        _renderedProcQueryKey = "";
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

        var scrollStyle = CreateSleekScrollBarStyle();

        // Device switcher strip
        var devScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _deviceBar,
            Margin = new Thickness(0, 0, 0, 12)
        };
        devScroll.Resources.Add(typeof(ScrollBar), scrollStyle);
        DockPanel.SetDock(devScroll, Dock.Top);
        dock.Children.Add(devScroll);

        // Tab strip (horizontally scrollable on narrow windows so all 5 tabs never clip)
        var tabScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _tabBar
        };
        tabScroll.Resources.Add(typeof(ScrollBar), scrollStyle);
        var tabWrap = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(4),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 14),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = tabScroll
        };
        DockPanel.SetDock(tabWrap, Dock.Top);
        dock.Children.Add(tabWrap);

        // Scrollable content body with sleek thin rounded dark scrollbar
        var bodyScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _contentBody
        };
        bodyScroll.Resources.Add(typeof(ScrollBar), scrollStyle);
        bodyScroll.SizeChanged += (_, _) =>
        {
            if (_activeTab == "processes" && _processSnap != null)
                UpdateProcessMetricsOnly(_processSnap);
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
                _toolsSnap = null;
                _lastProcessRev = 0;
                ResetTabCaches();
                _screenLastError = "";
                _screenClient.Disconnect(silent: true);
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
        AddTab("screen", "\uE7F8", "远程桌面", "按需 TCP 53319 实时看屏与键鼠操控，静止自动 0 fps 节能");
        AddTab("tools", "\uEC7A", "效率工具", "剪贴板防回环同步、64KB 流式快传文件、推网址与白名单快捷指令");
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
            if (_activeTab == "screen") _screenClient.Disconnect(silent: true);
            _activeTab = id;
            _lastProcessRev = 0;
            ResetTabCaches();
            RebuildTabs();
            if (id == "screen")
            {
                RenderScreenTab();
            }
            else
            {
                RenderLoadingState();
                await RefreshActiveTabAsync(renewLease: true);
            }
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

        // Remote Desktop manages its own TCP 53319 KeepAlive stream; never rebuild toolbar or renew HTTP lease on 2.5s tick.
        if (tab == "screen")
        {
            if (_screenRoot == null) RenderScreenTab();
            return;
        }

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
        else if (tab == "tools")
        {
            var snap = await _engine.GetToolsSnapshotAsync(target);
            if (!_isOpen || _targetDeviceId != target || _activeTab != "tools") return;
            _toolsSnap = snap;
            RenderToolsTab(snap);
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

    private static string BuildAudioStructureKey(AudioSnapshot snap)
    {
        var devs = string.Join("|", snap.Devices.Select(d => $"{d.Id}:{(d.IsDefault ? 1 : 0)}:{d.Name}"));
        var sess = string.Join("|", snap.Sessions.Select(s => $"{s.Id}:{s.Name}:{(s.Muted ? 1 : 0)}:{(s.Active ? 1 : 0)}"));
        return $"{snap.Ok}:{snap.Supported}:{snap.Error}:{snap.Note}:{snap.MasterMuted}::{devs}::{sess}";
    }

    internal void RenderAudioTab(AudioSnapshot snap)
    {
        _procRoot = null;
        _toolsRoot = null;
        _screenRoot = null;
        _displayStructureKey = "";
        _countdownTimer.Stop();

        var key = BuildAudioStructureKey(snap);
        if (key == _audioStructureKey && _audioMasterSlider != null)
        {
            // Structure unchanged: update slider readouts in place with ZERO DOM rebuild or hover flicker!
            _suppressSliderEvents = true;
            try
            {
                _audioMasterSlider.Value = Math.Clamp(snap.MasterVolume, 0, 1);
                if (_audioMasterPct != null) _audioMasterPct.Text = $"{(int)Math.Round(snap.MasterVolume * 100)}%";
                foreach (var s in snap.Sessions)
                {
                    if (_audioSessionBindings.TryGetValue(s.Id, out var pair))
                    {
                        pair.slider.Value = Math.Clamp(s.Volume, 0, 1);
                        pair.pct.Text = $"{(int)Math.Round(s.Volume * 100)}%";
                    }
                }
            }
            finally { _suppressSliderEvents = false; }
            return;
        }

        _audioStructureKey = key;
        _audioMasterSlider = null;
        _audioMasterPct = null;
        _audioSessionBindings.Clear();
        AudioRebuildCount++;
        _contentBody.Children.Clear();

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
        _audioMasterSlider = slider;
        _audioMasterPct = pctText;

        Grid.SetColumn(muteBtn, 0);
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(pctText, 2);
        volRow.Children.Add(muteBtn);
        volRow.Children.Add(slider);
        volRow.Children.Add(pctText);
        masterPanel.Children.Add(volRow);
        _contentBody.Children.Add(masterCard);

        // 2. Output Devices Card (fluid responsive 2-column grid — zero clipping at any window width)
        if (snap.Devices.Count > 0)
        {
            var devCard = CreateSectionCard("音频输出设备", "点击任意设备立即切换目标电脑的默认声音输出（耳机 / 音箱 / 显示器）");
            var devPanel = (StackPanel)devCard.Child;
            var devGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            devGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            devGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            devGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int devRows = (snap.Devices.Count + 1) / 2;
            for (int r = 0; r < devRows; r++)
            {
                devGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (r < devRows - 1) devGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            }
            for (int i = 0; i < snap.Devices.Count; i++)
            {
                var dev = snap.Devices[i];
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
                    Margin = new Thickness(10, 0, 0, 0),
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
                var devId = dev.Id;
                var devName = dev.Name;
                btn.Click += async (_, _) =>
                {
                    var next = await _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest
                    {
                        Action = "setDefaultDevice",
                        DeviceId = devId
                    });
                    _audioSnap = next;
                    RenderAudioTab(next);
                    if (next.Ok) _onToast($"已切换输出设备：{devName}");
                };
                PlaceInGrid(devGrid, btn, i / 2, i % 2);
            }
            devPanel.Children.Add(devGrid);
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
                _audioSessionBindings[sid] = (sSlider, sPct);

                Grid.SetColumn(nameCol, 0); Grid.SetColumn(sMuteBtn, 1); Grid.SetColumn(sSlider, 2); Grid.SetColumn(sPct, 3);
                g.Children.Add(nameCol); g.Children.Add(sMuteBtn); g.Children.Add(sSlider); g.Children.Add(sPct);
                rowBorder.Child = g;
                mixerPanel.Children.Add(rowBorder);
            }
        }
        _contentBody.Children.Add(mixerCard);
    }

    private static string BuildDisplayStructureKey(DisplayPowerSnapshot snap)
    {
        var disps = string.Join("|", snap.Displays.Select(d => $"{d.Id}:{d.Name}:{(d.SupportsBrightness ? 1 : 0)}:{(d.IsPrimary ? 1 : 0)}"));
        bool hasCountdown = !string.IsNullOrEmpty(snap.PendingPowerAction) && snap.PendingPowerRemainingSec > 0;
        return $"{snap.Ok}:{snap.Supported}:{snap.Error}:{snap.Note}:{snap.AllowRemotePower}:{snap.KeepAwake}:{hasCountdown}:{snap.PendingPowerAction}::{disps}";
    }

    internal void RenderDisplayTab(DisplayPowerSnapshot snap)
    {
        _procRoot = null;
        _toolsRoot = null;
        _screenRoot = null;
        _audioStructureKey = "";

        var key = BuildDisplayStructureKey(snap);
        if (key == _displayStructureKey && _contentBody.Children.Count > 0)
        {
            // Structure unchanged: update brightness sliders & countdown label in place with ZERO DOM rebuild!
            if (!string.IsNullOrEmpty(snap.PendingPowerAction) && snap.PendingPowerRemainingSec > 0)
            {
                _countdownTimer.Start();
                if (_displayCountdownText != null)
                {
                    string label = snap.PendingPowerAction == "restart" ? "重启" : "关机";
                    _displayCountdownText.Text = $"目标电脑将在 {snap.PendingPowerRemainingSec} 秒后{label} — 点击立即取消";
                }
            }
            else
            {
                _countdownTimer.Stop();
            }
            _suppressSliderEvents = true;
            try
            {
                foreach (var d in snap.Displays)
                {
                    if (_displayBrightnessBindings.TryGetValue(d.Id, out var pair))
                    {
                        pair.slider.Value = Math.Clamp(d.Brightness, 0, 1);
                        pair.pct.Text = $"{(int)Math.Round(d.Brightness * 100)}%";
                    }
                }
            }
            finally { _suppressSliderEvents = false; }
            return;
        }

        _displayStructureKey = key;
        _displayCountdownText = null;
        _displayBrightnessBindings.Clear();
        DisplayRebuildCount++;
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
            _displayCountdownText = new TextBlock
            {
                Text = $"目标电脑将在 {snap.PendingPowerRemainingSec} 秒后{label} — 点击立即取消",
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = HubUiKit.Solid(Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var cancelBtn = HubUiKit.CreateExactButton(
                _displayCountdownText,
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
                _displayBrightnessBindings[did] = (bSlider, pctText);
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

    internal void RenderProcessesTab(ProcessSnapshot snap)
    {
        _toolsRoot = null;
        _screenRoot = null;
        _audioStructureKey = "";
        _displayStructureKey = "";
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
        _procSearchBox = CreateStyledInput("按名称或进程号过滤实时任务列表");
        _procSearchBox.Text = _procQuery;
        _procSearchBox.FontSize = 13.5;
        _procSearchBox.TextChanged += (_, _) =>
        {
            _procQuery = _procSearchBox.Text.Trim();
            if (_procSearchPlaceholder != null)
                _procSearchPlaceholder.Visibility = string.IsNullOrEmpty(_procQuery) ? Visibility.Visible : Visibility.Collapsed;
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        };
        inputHost.Children.Add(_procSearchBox);
        inputHost.Children.Add(_procSearchPlaceholder);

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

        _procFilterRow = new WrapPanel { Orientation = Orientation.Horizontal };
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
        _procMetricsGrid.ColumnDefinitions.Clear();
        _procMetricsGrid.RowDefinitions.Clear();

        var m = snap.Metrics ?? new SystemMetrics();
        double memPct = m.MemTotalMb > 0 ? Math.Clamp((double)m.MemUsedMb / m.MemTotalMb * 100.0, 0, 100) : 0;
        var cpuTint = m.CpuPct >= 80 ? HubUiKit.DangerCoral : (m.CpuPct >= 50 ? HubUiKit.AccentAmber : HubUiKit.AccentSage);
        var memTint = memPct >= 85 ? HubUiKit.DangerCoral : (memPct >= 65 ? HubUiKit.AccentAmber : HubUiKit.AccentSage);

        var c0 = CreateMetricCard("处理器 CPU", $"{m.CpuPct:F1}%", $"共 {m.ProcessCount} 个进程", m.CpuPct / 100.0, cpuTint);
        var c1 = CreateMetricCard("内存 RAM", $"{memPct:F0}%", $"{m.MemUsedMb / 1024.0:F1} / {m.MemTotalMb / 1024.0:F1} GB", memPct / 100.0, memTint);
        var c2 = CreateMetricCard("网络流量", $"↓ {FormatRate(m.NetRxKbps)}", $"↑ {FormatRate(m.NetTxKbps)}", null, HubUiKit.AccentAmber);
        var c3 = CreateMetricCard("磁盘读写", $"读 {FormatRate(m.DiskReadKbps)}", $"写 {FormatRate(m.DiskWriteKbps)}", null, HubUiKit.AccentSage);

        bool narrow = ActualWidth > 0 && ActualWidth < 680;
        if (narrow)
        {
            _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _procMetricsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _procMetricsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            _procMetricsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PlaceInGrid(_procMetricsGrid, c0, 0, 0);
            PlaceInGrid(_procMetricsGrid, c1, 0, 1);
            PlaceInGrid(_procMetricsGrid, c2, 1, 0);
            PlaceInGrid(_procMetricsGrid, c3, 1, 1);
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                if (i < 3) _procMetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            }
            Grid.SetColumn(c0, 0);
            Grid.SetColumn(c1, 2);
            Grid.SetColumn(c2, 4);
            Grid.SetColumn(c3, 6);
            _procMetricsGrid.Children.Add(c0);
            _procMetricsGrid.Children.Add(c1);
            _procMetricsGrid.Children.Add(c2);
            _procMetricsGrid.Children.Add(c3);
        }
    }

    private void RebuildProcessFilterRow(int appCount)
    {
        if (_procFilterRow == null) return;
        var fKey = $"{_procSort}|{_procAppsOnly}|{_showLaunchDrawer}|{appCount}";
        if (fKey == _renderedProcFilterKey) return;
        _renderedProcFilterKey = fKey;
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
            btn.Margin = new Thickness(0, 0, 8, 6);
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
        appsFilterBtn.Margin = new Thickness(0, 0, 8, 6);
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
        launchToggle.Margin = new Thickness(0, 0, 0, 6);
        launchToggle.Click += (_, _) =>
        {
            _showLaunchDrawer = !_showLaunchDrawer;
            if (_procLaunchCard != null)
                _procLaunchCard.Visibility = _showLaunchDrawer ? Visibility.Visible : Visibility.Collapsed;
            if (_processSnap != null) RebuildLaunchDrawer(_processSnap);
            RebuildProcessFilterRow(_processSnap?.Apps.Count ?? appCount);
        };
        _procFilterRow.Children.Add(launchToggle);
    }

    private void RebuildLaunchDrawer(ProcessSnapshot snap)
    {
        if (_procLaunchCard == null) return;
        _procLaunchCard.Visibility = _showLaunchDrawer ? Visibility.Visible : Visibility.Collapsed;
        if (!_showLaunchDrawer) return;
        var lKey = string.Join("|", snap.Apps.Select(a => a.Id));
        if (lKey == _renderedLaunchKey && ((StackPanel)_procLaunchCard.Child).Children.Count > 2) return;
        _renderedLaunchKey = lKey;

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

        var appGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        appGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        appGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        appGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int rows = (snap.Apps.Count + 1) / 2;
        for (int r = 0; r < rows; r++)
        {
            appGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (r < rows - 1) appGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        }

        for (int i = 0; i < snap.Apps.Count; i++)
        {
            var app = snap.Apps[i];
            var tile = HubUiKit.CreateActionTile("\uE768", app.Name, app.Subtitle, active: false, danger: false, tooltip: $"在目标电脑启动：{app.Name}");
            var appId = app.Id;
            var appName = app.Name;
            tile.Click += async (_, _) =>
            {
                var next = await _engine.SendProcessActionAsync(_targetDeviceId, new ProcessActionRequest { Action = "launch", AppId = appId });
                _onToast(next.Ok ? $"已启动「{appName}」" : next.Error);
                _lastProcessRev = 0;
                await RefreshActiveTabAsync(renewLease: true);
            };
            PlaceInGrid(appGrid, tile, i / 2, i % 2);
        }
        stack.Children.Add(appGrid);
    }

    private void RebuildProcessRows(ProcessSnapshot snap)
    {
        if (_procListPanel == null) return;
        var qKey = $"{_procSort}|{_procQuery}|{_procAppsOnly}|{snap.AllowRemoteProcess}";
        if (snap.Rev > 0 && snap.Rev == _renderedProcRev && qKey == _renderedProcQueryKey) return;
        _renderedProcRev = snap.Rev;
        _renderedProcQueryKey = qKey;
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
                        _onToast(next.Ok ? $"已发送温和关闭：「{pname}」" : next.Error);
                        _lastProcessRev = 0;
                        await RefreshActiveTabAsync(renewLease: true);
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
                        _onToast(next.Ok ? $"已强制结束「{pname}」" : next.Error);
                        _lastProcessRev = 0;
                        await RefreshActiveTabAsync(renewLease: true);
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

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:F0} KB";
        return $"{bytes} B";
    }

    // ==================== Productivity Tools Tab (Clipboard + Streaming File + URL + Whitelisted Actions) ====================

    internal void RenderToolsTab(ToolsSnapshot snap)
    {
        _procRoot = null;
        _screenRoot = null;
        _audioStructureKey = "";
        _displayStructureKey = "";
        _countdownTimer.Stop();

        if (!snap.Supported)
        {
            _toolsRoot = null;
            _contentBody.Children.Clear();
            _contentBody.Children.Add(CreateInfoBanner(
                string.IsNullOrEmpty(snap.Error) ? snap.Note : snap.Error,
                isWarning: !snap.Ok));
            return;
        }

        if (_toolsRoot == null)
        {
            _contentBody.Children.Clear();
            _toolsRoot = BuildToolsTabShell();
            _contentBody.Children.Add(_toolsRoot);
        }

        if (_toolsErrorBanner != null)
        {
            if (!snap.Ok && !string.IsNullOrEmpty(snap.Error))
            {
                _toolsErrorBanner.Child = new TextBlock
                {
                    Text = snap.Error,
                    FontSize = 13,
                    Foreground = HubUiKit.Solid(Color.FromRgb(255, 214, 214)),
                    TextWrapping = TextWrapping.Wrap
                };
                _toolsErrorBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _toolsErrorBanner.Visibility = Visibility.Collapsed;
            }
        }

        if (_toolsClipPreview != null)
        {
            _toolsClipPreview.Text = string.IsNullOrWhiteSpace(snap.ClipboardPreview)
                ? "目标设备剪贴板当前为空或为非文本内容"
                : snap.ClipboardPreview;
            _toolsClipPreview.Foreground = HubUiKit.Solid(string.IsNullOrWhiteSpace(snap.ClipboardPreview) ? HubUiKit.InkMuted : HubUiKit.InkPrimary);
        }

        if (_toolsAutoSyncNote != null && _toolsAutoSyncBtn != null)
        {
            bool on = _engine.AutoClipboardSync;
            _toolsAutoSyncNote.Text = on
                ? "本机已开启事件驱动剪贴板同步（复制时自动推送给已开启同步的局域网设备，SHA-256 防回环）"
                : "本机后台自动同步已关闭（默认零监听占用，可随时点击右侧开启或使用上方一键互传）";
            _toolsAutoSyncBtn.Content = new TextBlock
            {
                Text = on ? "自动同步 · 已开启" : "开启自动同步",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = HubUiKit.Solid(on ? HubUiKit.AccentSage : HubUiKit.InkPrimary),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _toolsAutoSyncBtn.Background = HubUiKit.Solid(on ? Color.FromArgb(42, 143, 207, 179) : HubUiKit.BgDeep);
            _toolsAutoSyncBtn.BorderBrush = HubUiKit.Solid(on ? HubUiKit.AccentSage : HubUiKit.BorderSubtle);
        }

        if (_toolsFileStatus != null && !_uploadingFile)
        {
            var dest = string.IsNullOrEmpty(snap.ReceiveDir) ? "Downloads\\SoundIsle" : snap.ReceiveDir;
            _toolsFileStatus.Text = $"接收目录：{dest} · 64 KB 流式直写磁盘 + SHA-256 完整性校验";
        }

        RebuildRecentFilesList(snap.RecentFiles);
        RebuildQuickActionsGrid(snap.Actions);
    }

    private StackPanel BuildToolsTabShell()
    {
        var root = new StackPanel();

        _toolsErrorBanner = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.DangerBg),
            BorderBrush = HubUiKit.Solid(HubUiKit.DangerCoral),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 11, 16, 11),
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed
        };
        root.Children.Add(_toolsErrorBanner);

        // 1. Clipboard Sync Card
        var clipCard = CreateSectionCard("跨端剪贴板快传与同步", "一键互传本机与目标电脑的剪贴板，或开启基于事件监听的 SHA-256 防回环自动同步");
        var clipStack = (StackPanel)clipCard.Child;

        var previewBox = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = new Thickness(0, 4, 0, 10)
        };
        var prevCol = new StackPanel();
        prevCol.Children.Add(new TextBlock
        {
            Text = "目标设备剪贴板预览",
            FontSize = 11,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            Margin = new Thickness(0, 0, 0, 4)
        });
        _toolsClipPreview = new TextBlock
        {
            Text = "正在读取…",
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 76,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        prevCol.Children.Add(_toolsClipPreview);
        previewBox.Child = prevCol;
        clipStack.Children.Add(previewBox);

        var clipBtnRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        clipBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        clipBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        clipBtnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var pushClipBtn = HubUiKit.CreateActionTile("\uE724", "推送本机剪贴板 → 对方", "读取本机当前剪贴板文字并写入目标电脑");
        pushClipBtn.Click += async (_, _) =>
        {
            var localText = _engine.Tools.ReadClipboardText();
            if (string.IsNullOrEmpty(localText))
            {
                _onToast("本机剪贴板当前为空或不是文本");
                return;
            }
            var res = await _engine.PushClipboardAsync(_targetDeviceId, localText, auto: false);
            _onToast(res.Ok ? "已将本机剪贴板推送至目标设备" : res.Error);
            await RefreshActiveTabAsync(renewLease: true);
        };

        var pullClipBtn = HubUiKit.CreateActionTile("\uE896", "拉取对方剪贴板 → 本机", "读取目标电脑剪贴板并复制到本机立即粘贴");
        pullClipBtn.Click += async (_, _) =>
        {
            var res = await _engine.GetRemoteClipboardAsync(_targetDeviceId);
            if (!res.Ok) { _onToast(res.Error); return; }
            if (string.IsNullOrEmpty(res.Text)) { _onToast("目标设备剪贴板当前为空"); return; }
            _engine.Tools.WriteClipboardText(res.Text);
            _onToast("已复制目标设备剪贴板到本机");
        };

        Grid.SetColumn(pushClipBtn, 0); Grid.SetColumn(pullClipBtn, 2);
        clipBtnRow.Children.Add(pushClipBtn); clipBtnRow.Children.Add(pullClipBtn);
        clipStack.Children.Add(clipBtnRow);

        // Quick custom text send row
        var quickTextRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        quickTextRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        quickTextRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        quickTextRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _toolsClipInput = CreateStyledInput("输入任意文字（如验证码、口令、笔记）直接写入对方剪贴板");
        var sendTextBtn = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE724", "发送文字", HubUiKit.AccentAmber, HubUiKit.InkPrimary),
            HubUiKit.AccentAmberSoft, Color.FromArgb(68, 233, 152, 83), Color.FromArgb(95, 233, 152, 83), HubUiKit.AccentAmber,
            cornerRadius: 11, padding: new Thickness(14, 9, 14, 9), minHeight: 42, tooltip: "直接将输入框文本发送到目标电脑剪贴板");
        sendTextBtn.Click += async (_, _) =>
        {
            var txt = _toolsClipInput?.Text ?? "";
            if (string.IsNullOrWhiteSpace(txt)) { _onToast("请先输入要发送的文字"); return; }
            var res = await _engine.PushClipboardAsync(_targetDeviceId, txt, auto: false);
            if (res.Ok && _toolsClipInput != null) _toolsClipInput.Text = "";
            _onToast(res.Ok ? "已写入目标设备剪贴板" : res.Error);
            await RefreshActiveTabAsync(renewLease: true);
        };
        var clipInputWrap = WrapInputBox(_toolsClipInput);
        Grid.SetColumn(clipInputWrap, 0);
        Grid.SetColumn(sendTextBtn, 2);
        quickTextRow.Children.Add(clipInputWrap);
        quickTextRow.Children.Add(sendTextBtn);
        clipStack.Children.Add(quickTextRow);

        // Local auto clipboard sync toggle bar
        var syncBar = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13, 9, 13, 9)
        };
        var syncGrid = new Grid();
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        syncGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolsAutoSyncNote = new TextBlock
        {
            FontSize = 11.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        _toolsAutoSyncBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "开启自动同步", FontSize = 12.5, FontWeight = FontWeights.SemiBold },
            HubUiKit.BgDeep, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 10, padding: new Thickness(13, 7, 13, 7), minHeight: 38,
            tooltip: "开关本机的局域网后台剪贴板自动同步");
        _toolsAutoSyncBtn.Click += async (_, _) =>
        {
            bool nextState = !_engine.AutoClipboardSync;
            _engine.SaveAutoClipboardSync(nextState);
            _onToast(nextState ? "已开启后台自动剪贴板同步（事件驱动防回环）" : "已关闭后台自动剪贴板同步");
            await RefreshActiveTabAsync(renewLease: true);
        };
        Grid.SetColumn(_toolsAutoSyncNote, 0); Grid.SetColumn(_toolsAutoSyncBtn, 1);
        syncGrid.Children.Add(_toolsAutoSyncNote); syncGrid.Children.Add(_toolsAutoSyncBtn);
        syncBar.Child = syncGrid;
        clipStack.Children.Add(syncBar);
        root.Children.Add(clipCard);

        // 2. Remote Open URL Card
        var urlCard = CreateSectionCard("推送网址到目标电脑浏览器", "安全护栏：仅放行 http:// 与 https:// 网页链接，一键在对方默认浏览器中打开");
        var urlStack = (StackPanel)urlCard.Child;
        var urlRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _toolsUrlInput = CreateStyledInput("输入网址，如 https://github.com");
        var urlInputWrap = WrapInputBox(_toolsUrlInput);
        var openUrlBtn = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE774", "打开网页", HubUiKit.AccentAmber, HubUiKit.InkPrimary),
            HubUiKit.AccentAmberSoft, Color.FromArgb(68, 233, 152, 83), Color.FromArgb(95, 233, 152, 83), HubUiKit.AccentAmber,
            cornerRadius: 11, padding: new Thickness(13, 9, 13, 9), minHeight: 42, tooltip: "在目标电脑默认浏览器打开该链接");
        openUrlBtn.Click += async (_, _) =>
        {
            var raw = _toolsUrlInput?.Text.Trim() ?? "";
            var res = await _engine.SendOpenUrlAsync(_targetDeviceId, raw);
            if (res.Ok && _toolsUrlInput != null) _toolsUrlInput.Text = "";
            _onToast(res.Ok ? res.Message : res.Error);
        };

        var clipUrlBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "发剪贴板链接", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.InkPrimary) },
            HubUiKit.BgDeep, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 11, padding: new Thickness(12, 9, 12, 9), minHeight: 42, tooltip: "直接读取本机剪贴板中的网址并在目标电脑打开");
        clipUrlBtn.Click += async (_, _) =>
        {
            var clip = _engine.Tools.ReadClipboardText().Trim();
            if (!clip.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !clip.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                _onToast("本机剪贴板中未检测到 http/https 网址");
                return;
            }
            var res = await _engine.SendOpenUrlAsync(_targetDeviceId, clip);
            _onToast(res.Ok ? res.Message : res.Error);
        };

        Grid.SetColumn(urlInputWrap, 0); Grid.SetColumn(openUrlBtn, 2); Grid.SetColumn(clipUrlBtn, 4);
        urlRow.Children.Add(urlInputWrap); urlRow.Children.Add(openUrlBtn); urlRow.Children.Add(clipUrlBtn);
        urlStack.Children.Add(urlRow);
        root.Children.Add(urlCard);

        // 3. Streaming Chunked File Transfer Card
        var fileCard = CreateSectionCard("流式快传文件（零内存暴涨）", "以 64 KB 分块直写目标电脑 Downloads/SoundIsle 目录，自动完成 SHA-256 校验");
        var fileStack = (StackPanel)fileCard.Child;

        var sendFileBtn = HubUiKit.CreateActionTile("\uE898", "选择文件发送到目标电脑", "支持大文件流式传输（单文件上限 4GB），不占额外内存", active: true);
        sendFileBtn.Margin = new Thickness(0, 4, 0, 8);
        sendFileBtn.Click += async (_, _) =>
        {
            if (_uploadingFile) { _onToast("当前有文件正在传输中，请稍候"); return; }
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "选择要发送到目标电脑的文件" };
            if (dlg.ShowDialog() != true) return;
            _uploadingFile = true;
            if (_toolsFileStatus != null) _toolsFileStatus.Text = $"正在流式发送：{System.IO.Path.GetFileName(dlg.FileName)} …";
            try
            {
                var res = await _engine.SendFileStreamAsync(_targetDeviceId, dlg.FileName);
                _onToast(res.Ok ? $"{res.Message}（{FormatBytes(res.SizeBytes)}）" : res.Error);
            }
            finally
            {
                _uploadingFile = false;
                await RefreshActiveTabAsync(renewLease: true);
            }
        };
        fileStack.Children.Add(sendFileBtn);

        _toolsFileStatus = new TextBlock
        {
            FontSize = 11.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        fileStack.Children.Add(_toolsFileStatus);

        _toolsRecentFilesPanel = new StackPanel();
        fileStack.Children.Add(_toolsRecentFilesPanel);
        root.Children.Add(fileCard);

        // 4. Host-Whitelisted Quick Actions Card
        var actCard = CreateSectionCard("本机白名单快捷指令", "所有快捷指令均严格限定在目标电脑本机白名单内，绝不暴露远程 Shell");
        var actStack = (StackPanel)actCard.Child;
        _toolsActionsGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        _toolsActionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _toolsActionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        _toolsActionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actStack.Children.Add(_toolsActionsGrid);
        root.Children.Add(actCard);

        return root;
    }

    private void RebuildRecentFilesList(List<ReceivedFileRecord> files)
    {
        if (_toolsRecentFilesPanel == null) return;
        _toolsRecentFilesPanel.Children.Clear();
        if (files.Count == 0) return;

        _toolsRecentFilesPanel.Children.Add(new TextBlock
        {
            Text = "目标设备最近收到的文件",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            Margin = new Thickness(0, 2, 0, 6)
        });
        foreach (var f in files.Take(5))
        {
            var row = new Border
            {
                Background = HubUiKit.Solid(HubUiKit.BgDeep),
                BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(11, 7, 11, 7),
                Margin = new Thickness(0, 0, 0, 6),
                Child = new TextBlock
                {
                    Text = $"{f.FileName}  ·  {FormatBytes(f.SizeBytes)}{(string.IsNullOrEmpty(f.SenderAlias) ? "" : $"  ·  来自 {f.SenderAlias}")}",
                    FontSize = 12,
                    Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            _toolsRecentFilesPanel.Children.Add(row);
        }
    }

    private void RebuildQuickActionsGrid(List<QuickActionItem> actions)
    {
        if (_toolsActionsGrid == null) return;
        _toolsActionsGrid.Children.Clear();
        _toolsActionsGrid.RowDefinitions.Clear();

        int rows = (actions.Count + 1) / 2;
        for (int r = 0; r < rows; r++)
        {
            _toolsActionsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (r < rows - 1) _toolsActionsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        }

        for (int i = 0; i < actions.Count; i++)
        {
            var act = actions[i];
            string glyph = act.Id switch
            {
                "open_downloads" => "\uE8B7",
                "show_desktop" or "open_desktop" => "\uE7F4",
                "empty_clipboard" => "\uE74D",
                "open_sound_settings" => "\uE767",
                "open_display_settings" => "\uE7F8",
                "open_network_settings" => "\uE701",
                _ => "\uE945"
            };
            var tile = HubUiKit.CreateActionTile(glyph, act.Name, act.Subtitle);
            var aid = act.Id;
            tile.Click += async (_, _) =>
            {
                var res = await _engine.RunQuickActionAsync(_targetDeviceId, aid);
                _onToast(res.Ok ? res.Message : res.Error);
                if (aid == "empty_clipboard") await RefreshActiveTabAsync(renewLease: true);
            };
            PlaceInGrid(_toolsActionsGrid, tile, i / 2, i % 2);
        }
    }

    [ThreadStatic]
    private static ControlTemplate? _transparentInputTemplate;

    private static ControlTemplate GetTransparentInputTemplate()
    {
        return _transparentInputTemplate ??= (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                             TargetType="TextBox">
                <ScrollViewer x:Name="PART_ContentHost" Background="Transparent" VerticalAlignment="Center"/>
            </ControlTemplate>
            """);
    }

    private static TextBox CreateStyledInput(string tooltip) => new()
    {
        FontSize = 13,
        Height = double.NaN,
        Padding = new Thickness(0),
        Foreground = HubUiKit.Solid(HubUiKit.InkPrimary),
        CaretBrush = HubUiKit.Solid(HubUiKit.AccentAmber),
        Background = System.Windows.Media.Brushes.Transparent,
        BorderBrush = System.Windows.Media.Brushes.Transparent,
        BorderThickness = new Thickness(0),
        VerticalContentAlignment = VerticalAlignment.Center,
        FocusVisualStyle = null,
        Template = GetTransparentInputTemplate(),
        ToolTip = tooltip
    };

    private static Border WrapInputBox(TextBox box)
    {
        var placeholder = new TextBlock
        {
            Text = box.ToolTip as string ?? "",
            FontSize = 12.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkMuted),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed
        };
        box.TextChanged += (_, _) =>
            placeholder.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
        var g = new Grid();
        g.Children.Add(box);
        g.Children.Add(placeholder);
        return new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgDeep),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 0, 12, 0),
            Height = 42,
            Child = g
        };
    }

    // ==================== Phase 4 Remote Desktop Tab (On-Demand TCP 53319 + Full Mouse/Key/Unicode) ====================

    private void WireScreenClientEvents()
    {
        _screenClient.FrameReceived += (jpegBytes, w, h, fps, kbps) =>
        {
            // Decode off UI thread and Freeze so Dispatcher receives a ready-to-render GPU bitmap
            BitmapImage? bmp = null;
            try
            {
                using var ms = new MemoryStream(jpegBytes);
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                bmp = bi;
            }
            catch { return; }

            Dispatcher.BeginInvoke(() =>
            {
                if (!_isOpen || _activeTab != "screen" || _screenImage == null || bmp == null) return;
                _screenImage.Source = bmp;
                if (_screenPlaceholder != null) _screenPlaceholder.Visibility = Visibility.Collapsed;
                if (_screenStatsLabel != null)
                    _screenStatsLabel.Text = fps > 0.1 ? $"{fps:F0} fps · {kbps:F0} KB/s · {w}×{h}" : $"已连接 · {w}×{h}（画面静止节能中）";
            });
        };

        _screenClient.StatusReceived += st =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isOpen || _activeTab != "screen") return;
                _screenDisplayIdx = st.ActiveDisplayIndex;
                _screenLastError = st.Ok ? "" : st.Error;
                UpdateScreenControls();
            });
        };

        _screenClient.Disconnected += reason =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isOpen || _activeTab != "screen") return;
                if (!string.IsNullOrWhiteSpace(reason)) _screenLastError = reason;
                if (_screenImage != null) _screenImage.Source = null;
                if (_screenPlaceholder != null) _screenPlaceholder.Visibility = Visibility.Visible;
                UpdateScreenControls();
            });
        };
    }

    private (int maxW, int maxFps, int quality) CurrentScreenPreset() => _screenPresetIdx switch
    {
        0 => (960, 15, 62),
        2 => (1600, 30, 80),
        _ => (1280, 24, 72)
    };

    private void RenderScreenTab()
    {
        _procRoot = null;
        _toolsRoot = null;
        _audioStructureKey = "";
        _displayStructureKey = "";
        _countdownTimer.Stop();

        bool isMobilePeer = false;
        var peer = _engine.GetNearbyPeersSnapshot().FirstOrDefault(p => p.DeviceId == _targetDeviceId);
        if (peer != null && peer.Platform is "ios" or "android") isMobilePeer = true;

        if (isMobilePeer)
        {
            _screenRoot = null;
            _contentBody.Children.Clear();
            _contentBody.Children.Add(CreateInfoBanner(
                "手机端（iOS / Android）暂不作为远程桌面被控端；请切换到局域网 Windows 或 Mac 电脑即可开启实时看屏与键鼠操控。",
                isWarning: false));
            return;
        }

        if (_screenRoot == null)
        {
            _contentBody.Children.Clear();
            _screenRoot = BuildScreenTabShell();
            _contentBody.Children.Add(_screenRoot);
        }

        UpdateScreenControls();
    }

    private StackPanel BuildScreenTabShell()
    {
        var root = new StackPanel();

        _screenStatusBanner = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.DangerBg),
            BorderBrush = HubUiKit.Solid(HubUiKit.DangerCoral),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(15, 10, 15, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        root.Children.Add(_screenStatusBanner);

        // Top toolbar card
        var barCard = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var barStack = new StackPanel();

        var topLine = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        _screenControlRow = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _screenStatsLabel = new TextBlock
        {
            Text = "未连接 · 零带宽与 CPU 占用",
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            Margin = new Thickness(2, 4, 0, 2)
        };
        topLine.Children.Add(_screenControlRow);
        topLine.Children.Add(_screenStatsLabel);
        barStack.Children.Add(topLine);

        _screenDisplayRow = new WrapPanel { Orientation = Orientation.Horizontal };
        barStack.Children.Add(_screenDisplayRow);
        barCard.Child = barStack;
        root.Children.Add(barCard);

        // Interactive Desktop Canvas
        _screenCanvasFrame = new Border
        {
            Background = HubUiKit.Solid(Color.FromRgb(6, 10, 19)),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            MinHeight = 340,
            MaxHeight = 460,
            ClipToBounds = true,
            Focusable = true,
            FocusVisualStyle = null,
            Margin = new Thickness(0, 0, 0, 10)
        };

        var canvasGrid = new Grid();
        _screenImage = new WpfImage
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Arrow
        };
        RenderOptions.SetBitmapScalingMode(_screenImage, BitmapScalingMode.HighQuality);

        _screenPlaceholder = new TextBlock
        {
            Text = "按需远程桌面已就绪（当前零采集、零流量）\n点击上方「连接远程桌面」开始实时观看与键鼠操控\n画面静止自动降为 0 fps · 切离页面或断网 3.5 秒自动销毁流",
            FontSize = 13.5,
            Foreground = HubUiKit.Solid(HubUiKit.InkSecondary),
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            LineHeight = 24
        };
        canvasGrid.Children.Add(_screenImage);
        canvasGrid.Children.Add(_screenPlaceholder);
        _screenCanvasFrame.Child = canvasGrid;

        WireCanvasInputHandlers(_screenCanvasFrame, _screenImage);
        root.Children.Add(_screenCanvasFrame);

        // Bottom Shortcuts & Unicode Text Bar
        var inputCard = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 12, 14, 12)
        };
        var inStack = new StackPanel();
        var keysRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

        void AddKeyChip(string label, ushort code, string tip)
        {
            var b = HubUiKit.CreateExactButton(
                new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.InkPrimary) },
                HubUiKit.BgDeep, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
                cornerRadius: 9, padding: new Thickness(11, 6, 11, 6), minHeight: 36, tooltip: tip);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.Click += (_, _) => _ = _screenClient.SendKeyAsync(ScreenStreamProtocol.KeyTap, 0, code);
            keysRow.Children.Add(b);
        }

        AddKeyChip("Esc", ScreenStreamProtocol.KeyEscape, "发送 Escape 键");
        AddKeyChip("复制", ScreenStreamProtocol.KeyCopy, "发送 Ctrl+C (Win) / Cmd+C (Mac)");
        AddKeyChip("粘贴", ScreenStreamProtocol.KeyPaste, "发送 Ctrl+V (Win) / Cmd+V (Mac)");
        AddKeyChip("撤销", ScreenStreamProtocol.KeyUndo, "发送 Ctrl+Z (Win) / Cmd+Z (Mac)");
        AddKeyChip("切窗口", ScreenStreamProtocol.KeyTaskSwitch, "发送 Alt+Tab (Win) / Cmd+Tab (Mac)");
        AddKeyChip("显示桌面", ScreenStreamProtocol.KeyShowDesktop, "一键切换显示桌面");
        AddKeyChip("搜索", ScreenStreamProtocol.KeySearch, "打开目标电脑搜索栏");
        inStack.Children.Add(keysRow);

        var txtRow = new Grid();
        txtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        txtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        txtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _screenTextInput = CreateStyledInput("输入中文、英文或符号后点右侧发送，直接键入目标电脑当前焦点窗口");
        var txtWrap = WrapInputBox(_screenTextInput);
        var sendTxtBtn = HubUiKit.CreateExactButton(
            MakeIconLabel("\uE765", "输入文字", HubUiKit.AccentAmber, HubUiKit.InkPrimary),
            HubUiKit.AccentAmberSoft, Color.FromArgb(68, 233, 152, 83), Color.FromArgb(95, 233, 152, 83), HubUiKit.AccentAmber,
            cornerRadius: 11, padding: new Thickness(13, 8, 13, 8), minHeight: 42, tooltip: "以 Unicode 方式向目标电脑注入文字（完整支持中文）");
        sendTxtBtn.Click += async (_, _) =>
        {
            var txt = _screenTextInput?.Text ?? "";
            if (string.IsNullOrEmpty(txt)) return;
            if (!_screenClient.IsConnected) { _onToast("请先点击上方「连接远程桌面」"); return; }
            await _screenClient.SendTextAsync(txt);
            if (_screenTextInput != null) _screenTextInput.Text = "";
        };
        Grid.SetColumn(txtWrap, 0); Grid.SetColumn(sendTxtBtn, 2);
        txtRow.Children.Add(txtWrap); txtRow.Children.Add(sendTxtBtn);
        inStack.Children.Add(txtRow);

        inputCard.Child = inStack;
        root.Children.Add(inputCard);
        return root;
    }

    private void UpdateScreenControls()
    {
        if (_screenControlRow == null || _screenDisplayRow == null) return;
        ScreenToolbarRebuildCount++;
        _screenControlRow.Children.Clear();
        _screenDisplayRow.Children.Clear();

        bool connected = _screenClient.IsConnected;
        bool connecting = _screenClient.IsConnecting;

        if (_screenStatusBanner != null)
        {
            if (!string.IsNullOrWhiteSpace(_screenLastError))
            {
                _screenStatusBanner.Background = HubUiKit.Solid(HubUiKit.DangerBg);
                _screenStatusBanner.BorderBrush = HubUiKit.Solid(HubUiKit.DangerCoral);
                _screenStatusBanner.Child = new TextBlock { Text = _screenLastError, FontSize = 12.5, Foreground = HubUiKit.Solid(Color.FromRgb(255, 214, 214)), TextWrapping = TextWrapping.Wrap };
                _screenStatusBanner.Visibility = Visibility.Visible;
            }
            else if (connected && _screenClient.LastStatus != null && !string.IsNullOrWhiteSpace(_screenClient.LastStatus.Note))
            {
                bool readOnly = !_screenClient.LastStatus.InputAllowed;
                _screenStatusBanner.Background = HubUiKit.Solid(readOnly ? HubUiKit.AccentAmberSoft : HubUiKit.BgCard);
                _screenStatusBanner.BorderBrush = HubUiKit.Solid(readOnly ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle);
                _screenStatusBanner.Child = new TextBlock { Text = _screenClient.LastStatus.Note, FontSize = 12, Foreground = HubUiKit.Solid(HubUiKit.InkSecondary), TextWrapping = TextWrapping.Wrap };
                _screenStatusBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _screenStatusBanner.Visibility = Visibility.Collapsed;
            }
        }

        if (!connected && !connecting && _screenStatsLabel != null)
            _screenStatsLabel.Text = "未连接 · 零带宽与 CPU 占用";

        var connBtn = HubUiKit.CreateExactButton(
            MakeIconLabel(connected ? "\uE711" : "\uE768", connected ? "断开连接" : (connecting ? "正在连接…" : "连接远程桌面"),
                connected ? HubUiKit.DangerCoral : HubUiKit.AccentAmber, HubUiKit.InkPrimary),
            normalBg: connected ? HubUiKit.DangerBg : HubUiKit.AccentAmberSoft,
            hoverBg: connected ? HubUiKit.DangerBgHover : Color.FromArgb(68, 233, 152, 83),
            pressedBg: connected ? HubUiKit.DangerBgPressed : Color.FromArgb(95, 233, 152, 83),
            borderColor: connected ? HubUiKit.DangerCoral : HubUiKit.AccentAmber,
            cornerRadius: 11, padding: new Thickness(14, 8, 14, 8), minHeight: 40,
            tooltip: connected ? "立即断开远程桌面并释放目标电脑采集管线" : "连接目标电脑 TCP 53319 远程桌面流");
        connBtn.Margin = new Thickness(0, 0, 8, 6);
        connBtn.IsEnabled = !connecting;
        connBtn.Click += async (_, _) =>
        {
            if (_screenClient.IsConnecting) return;
            if (_screenClient.IsConnected)
            {
                _screenLastError = "";
                _screenClient.Disconnect();
                UpdateScreenControls();
                return;
            }
            if (_targetDeviceId == _engine.DeviceId)
                _onToast("提示：正在以本机自环模式预览，请注意避免画面套娃");
            if (!_engine.TryResolveStreamEndpoint(_targetDeviceId, out var ip, out var port))
            {
                _screenLastError = "设备离线或未获取到局域网地址";
                UpdateScreenControls();
                return;
            }
            _screenLastError = "";
            if (_screenStatsLabel != null) _screenStatsLabel.Text = $"正在连接 {ip}:{port} …";
            var (maxW, maxFps, quality) = CurrentScreenPreset();
            var task = _screenClient.ConnectAsync(ip, port, new ScreenHelloConfig
            {
                DisplayIndex = _screenDisplayIdx,
                MaxWidth = maxW,
                MaxFps = maxFps,
                Quality = quality
            });
            UpdateScreenControls();
            await task;
            UpdateScreenControls();
        };
        _screenControlRow.Children.Add(connBtn);

        string[] presets = { "流畅 960p", "均衡 1280p", "清晰 1600p" };
        for (int i = 0; i < presets.Length; i++)
        {
            int idx = i;
            bool on = _screenPresetIdx == idx;
            var pb = HubUiKit.CreateExactButton(
                new TextBlock { Text = presets[idx], FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = HubUiKit.Solid(on ? HubUiKit.AccentAmber : HubUiKit.InkSecondary) },
                normalBg: on ? HubUiKit.AccentAmberSoft : HubUiKit.BgDeep,
                hoverBg: HubUiKit.BgCardHover, pressedBg: HubUiKit.BgCardPressed,
                borderColor: on ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
                cornerRadius: 9, padding: new Thickness(11, 6, 11, 6), minHeight: 38, tooltip: $"切换画质与帧率档位：{presets[idx]}");
            pb.Margin = new Thickness(0, 0, 6, 6);
            pb.Click += async (_, _) =>
            {
                _screenPresetIdx = idx;
                UpdateScreenControls();
                if (_screenClient.IsConnected)
                {
                    var (w, fps, q) = CurrentScreenPreset();
                    await _screenClient.SendReconfigAsync(new ScreenHelloConfig { DisplayIndex = _screenDisplayIdx, MaxWidth = w, MaxFps = fps, Quality = q });
                }
            };
            _screenControlRow.Children.Add(pb);
        }

        // Display switcher strip when host reports multiple monitors
        var displays = _screenClient.LastStatus?.Displays;
        if (connected && displays != null && displays.Count > 1)
        {
            foreach (var d in displays)
            {
                int dIdx = d.Index;
                bool on = dIdx == _screenDisplayIdx;
                var db = HubUiKit.CreateExactButton(
                    new TextBlock { Text = $"{d.Name} ({d.Width}×{d.Height})", FontSize = 11.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = HubUiKit.Solid(on ? HubUiKit.AccentSage : HubUiKit.InkSecondary) },
                    normalBg: on ? Color.FromArgb(40, 143, 207, 179) : HubUiKit.BgDeep,
                    hoverBg: HubUiKit.BgCardHover, pressedBg: HubUiKit.BgCardPressed,
                    borderColor: on ? HubUiKit.AccentSage : HubUiKit.BorderSubtle,
                    cornerRadius: 9, padding: new Thickness(10, 5, 10, 5), minHeight: 34, tooltip: $"切换到 {d.Name}");
                db.Margin = new Thickness(0, 0, 6, 4);
                db.Click += async (_, _) =>
                {
                    _screenDisplayIdx = dIdx;
                    UpdateScreenControls();
                    var (w, fps, q) = CurrentScreenPreset();
                    await _screenClient.SendReconfigAsync(new ScreenHelloConfig { DisplayIndex = dIdx, MaxWidth = w, MaxFps = fps, Quality = q });
                };
                _screenDisplayRow.Children.Add(db);
            }
        }
    }

    private void WireCanvasInputHandlers(Border frame, WpfImage img)
    {
        bool TryNorm(System.Windows.Input.MouseEventArgs e, out double nx, out double ny, bool allowOutside = false)
        {
            nx = ny = 0;
            if (!_screenClient.IsConnected || img.ActualWidth < 4 || img.ActualHeight < 4) return false;
            var pt = e.GetPosition(img);
            if (!allowOutside && (pt.X < 0 || pt.Y < 0 || pt.X > img.ActualWidth || pt.Y > img.ActualHeight)) return false;
            nx = Math.Clamp(pt.X / img.ActualWidth, 0, 1);
            ny = Math.Clamp(pt.Y / img.ActualHeight, 0, 1);
            _lastCanvasNormX = nx;
            _lastCanvasNormY = ny;
            return true;
        }

        img.MouseMove += (_, e) =>
        {
            bool dragging = _pressedCanvasButton != null;
            if (!TryNorm(e, out var nx, out var ny, allowOutside: dragging)) return;
            long now = ProtocolJson.NowMillis();
            if (now - _lastMouseMoveSentMs < 20) return;
            _lastMouseMoveSentMs = now;
            _ = _screenClient.SendMouseAsync(ScreenStreamProtocol.MouseMove, nx, ny, displayIndex: (byte)_screenDisplayIdx);
        };

        img.MouseDown += (_, e) =>
        {
            frame.Focus();
            if (!TryNorm(e, out var nx, out var ny)) return;
            // Send faithful down/up pairs so rapid clicks naturally trigger native double/triple-click on host
            byte ev = e.ChangedButton switch
            {
                MouseButton.Left => ScreenStreamProtocol.MouseLeftDown,
                MouseButton.Right => ScreenStreamProtocol.MouseRightDown,
                MouseButton.Middle => ScreenStreamProtocol.MouseMiddleDown,
                _ => (byte)255
            };
            if (ev != 255)
            {
                _pressedCanvasButton = e.ChangedButton;
                img.CaptureMouse();
                _ = _screenClient.SendMouseAsync(ev, nx, ny, displayIndex: (byte)_screenDisplayIdx);
                e.Handled = true;
            }
        };

        img.MouseUp += (_, e) =>
        {
            bool wasCaptured = _pressedCanvasButton == e.ChangedButton;
            if (!TryNorm(e, out var nx, out var ny, allowOutside: wasCaptured)) return;
            byte ev = e.ChangedButton switch
            {
                MouseButton.Left => ScreenStreamProtocol.MouseLeftUp,
                MouseButton.Right => ScreenStreamProtocol.MouseRightUp,
                MouseButton.Middle => ScreenStreamProtocol.MouseMiddleUp,
                _ => (byte)255
            };
            if (ev != 255)
            {
                if (wasCaptured) _pressedCanvasButton = null;
                if (img.IsMouseCaptured) img.ReleaseMouseCapture();
                _ = _screenClient.SendMouseAsync(ev, nx, ny, displayIndex: (byte)_screenDisplayIdx);
                e.Handled = true;
            }
        };

        img.LostMouseCapture += (_, _) =>
        {
            if (_pressedCanvasButton == null || !_screenClient.IsConnected) return;
            byte ev = _pressedCanvasButton.Value switch
            {
                MouseButton.Left => ScreenStreamProtocol.MouseLeftUp,
                MouseButton.Right => ScreenStreamProtocol.MouseRightUp,
                MouseButton.Middle => ScreenStreamProtocol.MouseMiddleUp,
                _ => (byte)255
            };
            _pressedCanvasButton = null;
            if (ev != 255)
                _ = _screenClient.SendMouseAsync(ev, _lastCanvasNormX, _lastCanvasNormY, displayIndex: (byte)_screenDisplayIdx);
        };

        img.MouseWheel += (_, e) =>
        {
            if (!TryNorm(e, out var nx, out var ny)) return;
            short steps = (short)Math.Clamp(e.Delta / 120, -10, 10);
            if (steps == 0) steps = e.Delta > 0 ? (short)1 : (short)-1;
            _ = _screenClient.SendMouseAsync(ScreenStreamProtocol.MouseWheel, nx, ny, wheelDelta: steps, displayIndex: (byte)_screenDisplayIdx);
            e.Handled = true;
        };

        frame.PreviewKeyDown += (_, e) =>
        {
            if (!_screenClient.IsConnected) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            ushort canonical = MapWpfKeyToCanonical(key);
            if (canonical == 0) return;

            byte mods = 0;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            bool meta = (Keyboard.Modifiers & ModifierKeys.Windows) != 0;
            if (ctrl) mods |= ScreenStreamProtocol.ModCtrl;
            if (shift) mods |= ScreenStreamProtocol.ModShift;
            if (alt) mods |= ScreenStreamProtocol.ModAlt;
            if (meta) mods |= ScreenStreamProtocol.ModMeta;

            // Translate common Ctrl+C/V/Z/A to cross-OS semantic chords when controlling a macOS host
            bool remoteIsMac = string.Equals(_screenClient.LastStatus?.HostPlatform, "macos", StringComparison.OrdinalIgnoreCase);
            if (remoteIsMac && ctrl && !alt && !shift && !meta)
            {
                ushort semantic = canonical switch
                {
                    (ushort)'C' => ScreenStreamProtocol.KeyCopy,
                    (ushort)'V' => ScreenStreamProtocol.KeyPaste,
                    (ushort)'Z' => ScreenStreamProtocol.KeyUndo,
                    (ushort)'A' => ScreenStreamProtocol.KeySelectAll,
                    _ => (ushort)0
                };
                if (semantic != 0)
                {
                    _ = _screenClient.SendKeyAsync(ScreenStreamProtocol.KeyTap, 0, semantic);
                    e.Handled = true;
                    return;
                }
            }

            _ = _screenClient.SendKeyAsync(ScreenStreamProtocol.KeyTap, mods, canonical);
            e.Handled = true;
        };
    }

    internal static ushort MapWpfKeyToCanonical(Key k) => k switch
    {
        Key.Escape => ScreenStreamProtocol.KeyEscape,
        Key.Enter => ScreenStreamProtocol.KeyReturn,
        Key.Tab => ScreenStreamProtocol.KeyTab,
        Key.Back => ScreenStreamProtocol.KeyBackspace,
        Key.Delete => ScreenStreamProtocol.KeyDelete,
        Key.Insert => ScreenStreamProtocol.KeyInsert,
        Key.Space => ScreenStreamProtocol.KeySpace,
        Key.Left => ScreenStreamProtocol.KeyLeft,
        Key.Right => ScreenStreamProtocol.KeyRight,
        Key.Up => ScreenStreamProtocol.KeyUpKey,
        Key.Down => ScreenStreamProtocol.KeyDownKey,
        Key.Home => ScreenStreamProtocol.KeyHome,
        Key.End => ScreenStreamProtocol.KeyEnd,
        Key.PageUp => ScreenStreamProtocol.KeyPageUp,
        Key.PageDown => ScreenStreamProtocol.KeyPageDown,
        Key.OemMinus or Key.Subtract => ScreenStreamProtocol.KeyMinus,
        Key.OemPlus or Key.Add => ScreenStreamProtocol.KeyEqual,
        Key.OemOpenBrackets => ScreenStreamProtocol.KeyLeftBracket,
        Key.OemCloseBrackets => ScreenStreamProtocol.KeyRightBracket,
        Key.OemPipe or Key.OemBackslash => ScreenStreamProtocol.KeyBackslash,
        Key.OemSemicolon => ScreenStreamProtocol.KeySemicolon,
        Key.OemQuotes => ScreenStreamProtocol.KeyQuote,
        Key.OemTilde => ScreenStreamProtocol.KeyGrave,
        Key.OemComma => ScreenStreamProtocol.KeyComma,
        Key.OemPeriod or Key.Decimal => ScreenStreamProtocol.KeyPeriod,
        Key.OemQuestion or Key.Divide => ScreenStreamProtocol.KeySlash,
        >= Key.F1 and <= Key.F12 => (ushort)(30 + (k - Key.F1)),
        >= Key.D0 and <= Key.D9 => (ushort)('0' + (k - Key.D0)),
        >= Key.NumPad0 and <= Key.NumPad9 => (ushort)('0' + (k - Key.NumPad0)),
        >= Key.A and <= Key.Z => (ushort)('A' + (k - Key.A)),
        _ => 0
    };

    private static Style CreateSleekScrollBarStyle()
    {
        return (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                   TargetType="ScrollBar">
                <Setter Property="Width" Value="7"/>
                <Setter Property="MinWidth" Value="7"/>
                <Setter Property="Background" Value="Transparent"/>
                <Setter Property="Template">
                    <Setter.Value>
                        <ControlTemplate TargetType="ScrollBar">
                            <Grid Background="Transparent">
                                <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="Vertical">
                                    <Track.Thumb>
                                        <Thumb Cursor="Hand">
                                            <Thumb.Template>
                                                <ControlTemplate TargetType="Thumb">
                                                    <Border Background="#527B96BA" CornerRadius="3" Margin="2,2,0,2"/>
                                                </ControlTemplate>
                                            </Thumb.Template>
                                        </Thumb>
                                    </Track.Thumb>
                                </Track>
                            </Grid>
                        </ControlTemplate>
                    </Setter.Value>
                </Setter>
                <Style.Triggers>
                    <Trigger Property="Orientation" Value="Horizontal">
                        <Setter Property="Width" Value="Auto"/>
                        <Setter Property="MinWidth" Value="0"/>
                        <Setter Property="Height" Value="6"/>
                        <Setter Property="MinHeight" Value="6"/>
                        <Setter Property="Template">
                            <Setter.Value>
                                <ControlTemplate TargetType="ScrollBar">
                                    <Grid Background="Transparent">
                                        <Track x:Name="PART_Track" IsDirectionReversed="False" Orientation="Horizontal">
                                            <Track.Thumb>
                                                <Thumb Cursor="Hand">
                                                    <Thumb.Template>
                                                        <ControlTemplate TargetType="Thumb">
                                                            <Border Background="#527B96BA" CornerRadius="3" Margin="2,1,2,0"/>
                                                        </ControlTemplate>
                                                    </Thumb.Template>
                                                </Thumb>
                                            </Track.Thumb>
                                        </Track>
                                    </Grid>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Trigger>
                </Style.Triggers>
            </Style>
            """);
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
            if (_suppressSliderEvents) return;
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
