using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
        ScanBtn.Content = _engine.IsScanning ? "正在扫描局域网设备..." : "🔄 扫描附近设备";
        ScanBtn.Background = BrushFromHex(_engine.IsScanning ? "#1D4ED8" : "#3B82F6");

        var peers = _engine.GetNearbyPeersSnapshot();
        DeviceCountText.Text = peers.Count > 0
            ? $"已发现 {peers.Count} 台附近设备（共 {1 + peers.Count} 台）"
            : "本机 + 0 台附近设备";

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
                    (Style)FindResource("DarkButtonStyle"),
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

    internal static (string bg, string fg) PlatformColors(string platform) => platform.ToLowerInvariant() switch
    {
        "windows" => ("#1E3A5F", "#60A5FA"),
        "macos" => ("#332152", "#C084FC"),
        "ios" => ("#4C1D3D", "#F472B6"),
        "android" => ("#143C33", "#34D399"),
        _ => ("#1E293B", "#CBD5E1")
    };

    internal static SolidColorBrush BrushFromHex(string hex)
    {
        var converted = new BrushConverter().ConvertFromString(hex) as SolidColorBrush;
        return converted ?? new SolidColorBrush(Colors.White);
    }
}

internal sealed class PlayerCardWidget
{
    public Border Root { get; }
    private readonly Border _platformBadge;
    private readonly TextBlock _platformText;
    private readonly TextBlock _deviceNameText;
    private readonly Border _subTagBadge;
    private readonly TextBlock _subTagText;
    private readonly Border _appBadge;
    private readonly TextBlock _appText;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _trackText;
    private readonly Slider _slider;
    private readonly TextBlock _posText;
    private readonly TextBlock _durText;
    private readonly System.Windows.Controls.Button _toggleBtn;

    private PlayerState _lastPlayer = new();
    private bool _isDragging;

    public PlayerCardWidget(Style buttonStyle, Action<string, double> onCommand)
    {
        _platformText = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold };
        _platformBadge = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 8, 0), Child = _platformText };

        _deviceNameText = new TextBlock
        {
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = MainWindow.BrushFromHex("#F8FAFC"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        _subTagText = new TextBlock { FontSize = 10, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontWeight = FontWeights.SemiBold };
        _subTagBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = _subTagText };

        _appText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = MainWindow.BrushFromHex("#FACC15") };
        _appBadge = new Border { Background = MainWindow.BrushFromHex("#2E2A16"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Child = _appText };

        var topGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(_platformBadge, 0);
        Grid.SetColumn(_deviceNameText, 1);
        Grid.SetColumn(_subTagBadge, 2);
        Grid.SetColumn(_appBadge, 3);
        topGrid.Children.Add(_platformBadge);
        topGrid.Children.Add(_deviceNameText);
        topGrid.Children.Add(_subTagBadge);
        topGrid.Children.Add(_appBadge);

        _statusDot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _trackText = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var trackRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_statusDot, Dock.Left);
        trackRow.Children.Add(_statusDot);
        trackRow.Children.Add(_trackText);

        // Control 1: Progress Bar (Seek + Start Playing)
        _slider = new Slider
        {
            Minimum = 0,
            Maximum = 300,
            IsMoveToPointEnabled = true,
            Margin = new Thickness(0, 0, 0, 4)
        };
        _slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _isDragging = true));
        _slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            if (_isDragging)
            {
                _isDragging = false;
                onCommand("seek", _slider.Value);
            }
        }));
        _slider.PreviewMouseLeftButtonDown += (_, _) => _isDragging = true;
        _slider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_isDragging)
            {
                _isDragging = false;
                onCommand("seek", _slider.Value);
            }
        };
        _slider.ValueChanged += (_, _) =>
        {
            if (_isDragging)
                _posText.Text = ProtocolJson.FormatSeconds(_slider.Value);
        };

        _posText = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11, Foreground = MainWindow.BrushFromHex("#94A3B8") };
        _durText = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11, Foreground = MainWindow.BrushFromHex("#94A3B8"), HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var timeGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        timeGrid.Children.Add(_posText);
        timeGrid.Children.Add(_durText);

        // Controls 2, 3, 4: Previous, Play/Pause, Next (ONLY 4 controls total!)
        var prevBtn = new System.Windows.Controls.Button { Content = "⏮ 上一章", Style = buttonStyle, Background = MainWindow.BrushFromHex("#24334E"), Margin = new Thickness(0, 0, 8, 0) };
        prevBtn.Click += (_, _) => onCommand("prev", 0);

        _toggleBtn = new System.Windows.Controls.Button { Content = "▶ 播放", Style = buttonStyle, Background = MainWindow.BrushFromHex("#3B82F6"), FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) };
        _toggleBtn.Click += (_, _) => onCommand("toggle", 0);

        var nextBtn = new System.Windows.Controls.Button { Content = "⏭ 下一章", Style = buttonStyle, Background = MainWindow.BrushFromHex("#24334E") };
        nextBtn.Click += (_, _) => onCommand("next", 0);

        var btnGrid = new Grid();
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        btnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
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
        body.Children.Add(_slider);
        body.Children.Add(timeGrid);
        body.Children.Add(btnGrid);

        Root = new Border
        {
            Background = MainWindow.BrushFromHex("#162036"),
            BorderBrush = MainWindow.BrushFromHex("#24334F"),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 12),
            Child = body
        };
    }

    public void Update(string deviceName, string platform, string subTag, PlayerState player, long nowMs)
    {
        _lastPlayer = player.Clone();

        _platformText.Text = ProtocolJson.PlatformDisplayName(platform);
        var (badgeBg, badgeFg) = MainWindow.PlatformColors(platform);
        _platformBadge.Background = MainWindow.BrushFromHex(badgeBg);
        _platformText.Foreground = MainWindow.BrushFromHex(badgeFg);

        _deviceNameText.Text = deviceName;

        _subTagText.Text = subTag;
        bool isSelf = subTag == "本机";
        _subTagBadge.Background = MainWindow.BrushFromHex(isSelf ? "#222E44" : "#143C33");
        _subTagText.Foreground = MainWindow.BrushFromHex(isSelf ? "#94A3B8" : "#34D399");

        if (!string.IsNullOrWhiteSpace(player.AppName))
        {
            _appText.Text = player.AppName;
            _appBadge.Visibility = Visibility.Visible;
        }
        else
        {
            _appBadge.Visibility = Visibility.Collapsed;
        }

        _statusDot.Fill = MainWindow.BrushFromHex(player.IsPlaying ? "#10B981" : "#64748B");
        _trackText.Text = player.DisplayTrackLine();
        _trackText.Foreground = MainWindow.BrushFromHex(player.HasMedia ? "#E2E8F0" : "#64748B");

        _toggleBtn.Content = player.IsPlaying ? "⏸ 暂停" : "▶ 播放";
        _toggleBtn.Background = MainWindow.BrushFromHex(player.IsPlaying ? "#10B981" : "#3B82F6");
        Root.BorderBrush = MainWindow.BrushFromHex(player.IsPlaying ? "#10B981" : "#24334F");

        TickTimeline(nowMs);
    }

    public void TickTimeline(long nowMs)
    {
        if (_isDragging) return;
        var maxDur = Math.Max(1.0, _lastPlayer.Duration > 0 ? _lastPlayer.Duration : 300.0);
        var pos = Math.Min(maxDur, _lastPlayer.LivePosition(nowMs));
        _slider.Maximum = maxDur;
        _slider.Value = pos;
        _posText.Text = ProtocolJson.FormatSeconds(pos);
        _durText.Text = _lastPlayer.Duration > 0 ? ProtocolJson.FormatSeconds(_lastPlayer.Duration) : "--:--";
    }
}
