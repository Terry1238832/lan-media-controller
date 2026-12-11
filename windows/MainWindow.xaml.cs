using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LanMediaController.Models;
using LanMediaController.Services;

namespace LanMediaController;

public partial class MainWindow : Window
{
    private readonly SyncEngine _engine = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly Dictionary<string, PlayerCardWidget> _cards = new();
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _reallyExiting;
    private bool _engineStarted;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();

        DeviceNameBox.Text = _engine.DeviceName;
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();
        _engine.StateUpdated += () => Dispatcher.BeginInvoke(RefreshUI);

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _uiTimer.Tick += (_, _) => UpdateCardTimelinesOnly();
        _uiTimer.Start();

        SetupTrayIcon();

        // Start sync engine immediately (even when launched minimized to system tray on boot!)
        _ = StartEngineOnceAsync();

        if (startMinimized)
        {
            WindowState = WindowState.Minimized;
            ShowInTaskbar = true;
            Hide();
        }
    }

    private async Task StartEngineOnceAsync()
    {
        if (_engineStarted) return;
        _engineStarted = true;
        RefreshUI();
        await _engine.StartAsync();
        RefreshUI();
    }

    private void SetupTrayIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            System.Drawing.Icon? appIcon = !string.IsNullOrEmpty(exePath) ? System.Drawing.Icon.ExtractAssociatedIcon(exePath) : null;
            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Text = "四端局域网媒体控制器",
                Icon = appIcon ?? System.Drawing.SystemIcons.Application,
                Visible = true
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开主窗口", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
            menu.Items.Add("扫描附近设备", null, (_, _) => _ = _engine.ScanNearbyDevicesAsync());
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("退出程序", null, (_, _) => Dispatcher.Invoke(ExitCompletely));
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);
        }
        catch { }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        RefreshUI();
    }

    private void ExitCompletely()
    {
        _reallyExiting = true;
        _uiTimer.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _engine.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_reallyExiting && _trayIcon != null)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void SaveNameBtn_Click(object sender, RoutedEventArgs e)
    {
        _engine.SaveDeviceName(DeviceNameBox.Text);
    }

    private void AutoStartCheck_Click(object sender, RoutedEventArgs e)
    {
        bool desired = AutoStartCheck.IsChecked == true;
        AutoStartManager.SetEnabled(desired);
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();
    }

    private async void ScanBtn_Click(object sender, RoutedEventArgs e)
    {
        await _engine.ScanNearbyDevicesAsync();
    }

    private void ToggleManualIpBtn_Click(object sender, RoutedEventArgs e)
    {
        ManualIpPanel.Visibility = ManualIpPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (ManualIpPanel.Visibility == Visibility.Visible)
            ManualIpBox.Focus();
    }

    private async void ConnectIpBtn_Click(object sender, RoutedEventArgs e)
    {
        ConnectIpBtn.Content = "连接中...";
        var ok = await _engine.ConnectManualIpAsync(ManualIpBox.Text);
        ConnectIpBtn.Content = ok ? "已连接" : "未响应";
        if (ok) ManualIpBox.Text = "";
        await Task.Delay(1200);
        ConnectIpBtn.Content = "直连";
    }

    private void RefreshUI()
    {
        LanNameText.Text = _engine.DisplayedLanName;
        ScanBtn.Content = _engine.IsScanning ? "正在扫描局域网..." : "扫描附近设备";
        ScanBtn.Background = _engine.IsScanning ? CobaltGradientBrush() : BrushFromHex("#111418");

        var peers = _engine.GetNearbyPeersSnapshot();
        DeviceCountText.Text = peers.Count > 0
            ? $"在线 {1 + peers.Count} 台（含 {peers.Count} 台附近设备）"
            : "本机 · 0 台附近设备";

        var desired = new List<(string id, string alias, string platform, string subTag, PlayerState player)>
        {
            (_engine.DeviceId, _engine.DeviceName, "windows", "本机", _engine.GetLocalPlayerSnapshot())
        };
        foreach (var p in peers)
        {
            var tag = string.IsNullOrEmpty(p.Ip) ? "局域网" : p.Ip;
            desired.Add((p.DeviceId, p.Alias, p.Platform, tag, p.Player));
        }

        var desiredIds = desired.Select(d => d.id).ToHashSet();
        var toRemove = _cards.Keys.Where(k => !desiredIds.Contains(k)).ToList();
        foreach (var id in toRemove)
        {
            PlayersContainer.Children.Remove(_cards[id].Root);
            _cards.Remove(id);
        }

        var now = ProtocolJson.NowMillis();
        foreach (var item in desired)
        {
            if (!_cards.TryGetValue(item.id, out var card))
            {
                var targetId = item.id;
                card = new PlayerCardWidget(
                    (Style)FindResource("LightPillButtonStyle"),
                    (Style)FindResource("ObsidianButtonStyle"),
                    (action, pos) => _engine.SendCommand(targetId, action, pos));
                _cards[targetId] = card;
                PlayersContainer.Children.Add(card.Root);
            }
            card.Update(item.alias, item.platform, item.subTag, item.player, now);
        }
    }

    private void UpdateCardTimelinesOnly()
    {
        var now = ProtocolJson.NowMillis();
        foreach (var card in _cards.Values)
            card.TickTimeline(now);
    }

    internal static System.Windows.Media.Color ColorFromHex(string hex)
    {
        return System.Windows.Media.ColorConverter.ConvertFromString(hex) is System.Windows.Media.Color c
            ? c
            : Colors.White;
    }

    internal static SolidColorBrush BrushFromHex(string hex)
    {
        return new SolidColorBrush(ColorFromHex(hex));
    }

    internal static LinearGradientBrush CobaltGradientBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop(ColorFromHex("#2D96FF"), 0.0));
        brush.GradientStops.Add(new GradientStop(ColorFromHex("#1264EB"), 1.0));
        return brush;
    }
}

/// <summary>
/// Dinggao-inspired Precision Vernier Caliper Scrubber with rhythmic every-5th-tick hierarchy,
/// smooth edge alpha fade-out, cobalt focus illumination, and optical liquid-glass bead thumb.
/// </summary>
internal sealed class VernierScrubber : Grid
{
    private const int TickCount = 41;
    private readonly Canvas _canvas = new() { Height = 30, Background = System.Windows.Media.Brushes.Transparent };
    private readonly Border _trackBg;
    private readonly Border _trackFill;
    private readonly List<System.Windows.Shapes.Rectangle> _ticks = new(TickCount);
    private readonly Border _thumb;
    private readonly DropShadowEffect _thumbShadow;

    private double _maximum = 300.0;
    private double _value = 0.0;
    private bool _isPlaying = false;
    private bool _isDragging = false;

    public event Action<double>? PreviewValueChanged;
    public event Action<double>? SeekCommitted;

    public bool IsDragging => _isDragging;

    public VernierScrubber()
    {
        Height = 30;
        Cursor = System.Windows.Input.Cursors.Hand;
        ClipToBounds = false;

        _trackBg = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = MainWindow.BrushFromHex("#E8EEF6"),
            IsHitTestVisible = false
        };
        _trackFill = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = MainWindow.CobaltGradientBrush(),
            IsHitTestVisible = false
        };

        _canvas.Children.Add(_trackBg);
        _canvas.Children.Add(_trackFill);

        for (int i = 0; i < TickCount; i++)
        {
            bool major = (i % 5 == 0);
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = major ? 1.5 : 1.0,
                Height = major ? 12.0 : 6.0,
                RadiusX = 0.75,
                RadiusY = 0.75,
                IsHitTestVisible = false
            };
            _ticks.Add(rect);
            _canvas.Children.Add(rect);
        }

        // Optical Liquid-Glass Lens Thumb
        var thumbFill = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        thumbFill.GradientStops.Add(new GradientStop(MainWindow.ColorFromHex("#FFFFFF"), 0.0));
        thumbFill.GradientStops.Add(new GradientStop(MainWindow.ColorFromHex("#E4F2FF"), 1.0));

        _thumbShadow = new DropShadowEffect
        {
            Color = MainWindow.ColorFromHex("#1677FF"),
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.28
        };

        var innerDot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = MainWindow.BrushFromHex("#1677FF"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        _thumb = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = thumbFill,
            BorderBrush = MainWindow.BrushFromHex("#4AA8FF"),
            BorderThickness = new Thickness(1.5),
            Effect = _thumbShadow,
            Child = innerDot,
            IsHitTestVisible = false
        };
        _canvas.Children.Add(_thumb);

        Children.Add(_canvas);

        SizeChanged += (_, _) => Redraw();
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) =>
        {
            if (_isDragging)
            {
                _isDragging = false;
                SeekCommitted?.Invoke(_value);
            }
        };
    }

    public void SetState(double value, double maximum, bool isPlaying)
    {
        _maximum = Math.Max(1.0, maximum);
        _isPlaying = isPlaying;
        if (!_isDragging)
            _value = Math.Clamp(value, 0.0, _maximum);
        Redraw();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDragging = true;
        CaptureMouse();
        UpdateFromPointer(e.GetPosition(_canvas).X);
        e.Handled = true;
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isDragging) return;
        UpdateFromPointer(e.GetPosition(_canvas).X);
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        UpdateFromPointer(e.GetPosition(_canvas).X);
        _isDragging = false;
        ReleaseMouseCapture();
        SeekCommitted?.Invoke(_value);
        e.Handled = true;
    }

    private void UpdateFromPointer(double x)
    {
        double pad = 9.0;
        double usable = Math.Max(1.0, _canvas.ActualWidth - pad * 2.0);
        double ratio = Math.Clamp((x - pad) / usable, 0.0, 1.0);
        _value = ratio * _maximum;
        Redraw();
        PreviewValueChanged?.Invoke(_value);
    }

    private void Redraw()
    {
        double w = _canvas.ActualWidth;
        if (w <= 20) return;

        double pad = 9.0;
        double usable = Math.Max(1.0, w - pad * 2.0);
        double ratio = Math.Clamp(_value / _maximum, 0.0, 1.0);
        double thumbX = pad + ratio * usable;

        double trackY = 18.0;
        _trackBg.Width = usable;
        Canvas.SetLeft(_trackBg, pad);
        Canvas.SetTop(_trackBg, trackY);

        _trackFill.Width = Math.Max(0.0, ratio * usable);
        Canvas.SetLeft(_trackFill, pad);
        Canvas.SetTop(_trackFill, trackY);

        var activeMajor = MainWindow.BrushFromHex("#1677FF");
        var activeMinor = MainWindow.BrushFromHex("#79BCFF");
        var idleMajor = MainWindow.BrushFromHex("#BAC6D6");
        var idleMinor = MainWindow.BrushFromHex("#DAE2EC");

        for (int i = 0; i < TickCount; i++)
        {
            double frac = (double)i / (TickCount - 1);
            double tx = pad + frac * usable;
            bool major = (i % 5 == 0);
            bool passed = frac <= ratio + 0.004;

            // Smooth alpha fade-out at both ends (Dinggao rhythmic rule)
            double edgeDist = Math.Min(frac, 1.0 - frac);
            double edgeAlpha = Math.Clamp(edgeDist / 0.16, 0.22, 1.0);

            var rect = _ticks[i];
            rect.Fill = passed ? (major ? activeMajor : activeMinor) : (major ? idleMajor : idleMinor);
            rect.Opacity = edgeAlpha;
            Canvas.SetLeft(rect, tx - rect.Width * 0.5);
            Canvas.SetTop(rect, major ? 3.0 : 8.0);
        }

        double thumbSize = _isDragging ? 20.0 : 18.0;
        _thumb.Width = thumbSize;
        _thumb.Height = thumbSize;
        _thumb.CornerRadius = new CornerRadius(thumbSize * 0.5);
        _thumb.BorderBrush = MainWindow.BrushFromHex(_isPlaying || _isDragging ? "#1677FF" : "#8CC4FF");
        _thumbShadow.Opacity = (_isPlaying || _isDragging) ? 0.34 : 0.16;

        Canvas.SetLeft(_thumb, thumbX - thumbSize * 0.5);
        Canvas.SetTop(_thumb, trackY + 1.5 - thumbSize * 0.5);
    }
}

internal sealed class PlayerCardWidget
{
    public Border Root { get; }
    private readonly DropShadowEffect _cardShadow;
    private readonly TextBlock _platformText;
    private readonly TextBlock _deviceNameText;
    private readonly Ellipse _peerLiveDot;
    private readonly TextBlock _subTagText;
    private readonly Border _appBadge;
    private readonly TextBlock _appText;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _trackText;
    private readonly VernierScrubber _scrubber;
    private readonly TextBlock _posText;
    private readonly TextBlock _durText;
    private readonly System.Windows.Controls.Button _toggleBtn;

    private PlayerState _lastPlayer = new();

    public PlayerCardWidget(Style lightPillStyle, Style obsidianStyle, Action<string, double> onCommand)
    {
        _platformText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MainWindow.BrushFromHex("#3D4858")
        };
        var platformBadge = new Border
        {
            Background = MainWindow.BrushFromHex("#F2F5F9"),
            BorderBrush = MainWindow.BrushFromHex("#E5EBF2"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(0, 0, 8, 0),
            Child = _platformText
        };

        _deviceNameText = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = MainWindow.BrushFromHex("#111418"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _peerLiveDot = new Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            Fill = MainWindow.BrushFromHex("#1677FF"),
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _subTagText = new TextBlock
        {
            FontSize = 10.5,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontWeight = FontWeights.Medium,
            Foreground = MainWindow.BrushFromHex("#647082"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var subTagContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        subTagContent.Children.Add(_peerLiveDot);
        subTagContent.Children.Add(_subTagText);

        var subTagBadge = new Border
        {
            Background = MainWindow.BrushFromHex("#F5F7FA"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2.5, 7, 2.5),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = subTagContent
        };

        _appText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MainWindow.BrushFromHex("#1261D9")
        };
        _appBadge = new Border
        {
            Background = MainWindow.BrushFromHex("#EEF6FF"),
            BorderBrush = MainWindow.BrushFromHex("#D4E8FF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 2.5, 8, 2.5),
            Margin = new Thickness(6, 0, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _appText
        };

        var topGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(platformBadge, 0);
        Grid.SetColumn(_deviceNameText, 1);
        Grid.SetColumn(subTagBadge, 2);
        Grid.SetColumn(_appBadge, 3);
        topGrid.Children.Add(platformBadge);
        topGrid.Children.Add(_deviceNameText);
        topGrid.Children.Add(subTagBadge);
        topGrid.Children.Add(_appBadge);

        _statusDot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _trackText = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var trackRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_statusDot, Dock.Left);
        trackRow.Children.Add(_statusDot);
        trackRow.Children.Add(_trackText);

        // Control 1: Precision Vernier Progress Scrubber (Seek + Start Playing)
        _scrubber = new VernierScrubber { Margin = new Thickness(0, 2, 0, 4) };
        _scrubber.PreviewValueChanged += val =>
        {
            _posText.Text = ProtocolJson.FormatSeconds(val);
            _posText.Foreground = MainWindow.BrushFromHex("#1677FF");
        };
        _scrubber.SeekCommitted += val =>
        {
            _posText.Foreground = MainWindow.BrushFromHex("#5C6776");
            onCommand("seek", val);
        };

        _posText = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = MainWindow.BrushFromHex("#5C6776")
        };
        _durText = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 11.5,
            Foreground = MainWindow.BrushFromHex("#94A0B0"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        var timeGrid = new Grid { Margin = new Thickness(2, 0, 2, 14) };
        timeGrid.Children.Add(_posText);
        timeGrid.Children.Add(_durText);

        // Controls 2, 3, 4: Previous, Play/Pause, Next (Strictly ONLY 4 controls total!)
        var prevBtn = new System.Windows.Controls.Button
        {
            Content = "⏮  上一章",
            Style = lightPillStyle,
            Margin = new Thickness(0, 0, 8, 0)
        };
        prevBtn.Click += (_, _) => onCommand("prev", 0);

        _toggleBtn = new System.Windows.Controls.Button
        {
            Content = "▶  播放",
            Style = obsidianStyle,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 8, 0)
        };
        _toggleBtn.Click += (_, _) => onCommand("toggle", 0);

        var nextBtn = new System.Windows.Controls.Button
        {
            Content = "下一章  ⏭",
            Style = lightPillStyle
        };
        nextBtn.Click += (_, _) => onCommand("next", 0);

        var btnGrid = new Grid();
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.18, GridUnitType.Star) });
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(prevBtn, 0);
        Grid.SetColumn(_toggleBtn, 1);
        Grid.SetColumn(nextBtn, 2);
        btnGrid.Children.Add(prevBtn);
        btnGrid.Children.Add(_toggleBtn);
        btnGrid.Children.Add(nextBtn);

        var body = new StackPanel();
        body.Children.Add(topGrid);
        body.Children.Add(trackRow);
        body.Children.Add(_scrubber);
        body.Children.Add(timeGrid);
        body.Children.Add(btnGrid);

        _cardShadow = new DropShadowEffect
        {
            Color = MainWindow.ColorFromHex("#0F172A"),
            BlurRadius = 16,
            ShadowDepth = 3,
            Direction = 270,
            Opacity = 0.05
        };

        Root = new Border
        {
            Background = MainWindow.BrushFromHex("#FFFFFF"),
            BorderBrush = MainWindow.BrushFromHex("#E6ECF4"),
            BorderThickness = new Thickness(1.1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 0, 0, 14),
            Effect = _cardShadow,
            Child = body
        };
    }

    public void Update(string deviceName, string platform, string subTag, PlayerState player, long nowMs)
    {
        _lastPlayer = player.Clone();

        _platformText.Text = ProtocolJson.PlatformDisplayName(platform);
        _deviceNameText.Text = deviceName;

        bool isSelf = subTag == "本机";
        _peerLiveDot.Visibility = isSelf ? Visibility.Collapsed : Visibility.Visible;
        _subTagText.Text = subTag;

        if (!string.IsNullOrWhiteSpace(player.AppName))
        {
            _appText.Text = player.AppName;
            _appBadge.Visibility = Visibility.Visible;
        }
        else
        {
            _appBadge.Visibility = Visibility.Collapsed;
        }

        _statusDot.Fill = MainWindow.BrushFromHex(player.IsPlaying ? "#1677FF" : "#CBD5E1");
        _trackText.Text = player.DisplayTrackLine();
        _trackText.Foreground = MainWindow.BrushFromHex(player.HasMedia ? "#1E293B" : "#94A0B0");

        _toggleBtn.Content = player.IsPlaying ? "⏸  暂停" : "▶  播放";
        _toggleBtn.Background = player.IsPlaying ? MainWindow.CobaltGradientBrush() : MainWindow.BrushFromHex("#111418");

        // Active playing card receives Dinggao subtle cool ice-blue transmitted shadow & crisp hairline
        Root.BorderBrush = MainWindow.BrushFromHex(player.IsPlaying ? "#94C8FF" : "#E6ECF4");
        _cardShadow.Color = MainWindow.ColorFromHex(player.IsPlaying ? "#1677FF" : "#0F172A");
        _cardShadow.Opacity = player.IsPlaying ? 0.11 : 0.05;
        _cardShadow.BlurRadius = player.IsPlaying ? 20 : 16;

        TickTimeline(nowMs);
    }

    public void TickTimeline(long nowMs)
    {
        if (_scrubber.IsDragging) return;
        var maxDur = Math.Max(1.0, _lastPlayer.Duration > 0 ? _lastPlayer.Duration : 300.0);
        var pos = Math.Min(maxDur, _lastPlayer.LivePosition(nowMs));
        _scrubber.SetState(pos, maxDur, _lastPlayer.IsPlaying);
        _posText.Text = ProtocolJson.FormatSeconds(pos);
        _posText.Foreground = MainWindow.BrushFromHex(_lastPlayer.IsPlaying ? "#1677FF" : "#5C6776");
        _durText.Text = _lastPlayer.Duration > 0 ? ProtocolJson.FormatSeconds(_lastPlayer.Duration) : "--:--";
    }
}
