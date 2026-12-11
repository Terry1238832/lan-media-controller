using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using LanMediaController.Models;
using LanMediaController.Services;
using LanMediaController.UI;

namespace LanMediaController;

public partial class MainWindow : Window
{
    private readonly SyncEngine _engine = new();
    private readonly ForegroundMotionHost _motionHost;
    private readonly DispatcherTimer _uiTimer;
    private readonly Dictionary<string, PlayerDeckCard> _cards = new();

    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _reallyExiting;
    private bool _engineStarted;
    private bool _isVisualSuspended;
    private double _scanAngle;
    private bool _drawerOpen;
    private double _drawerProgress;
    private double _drawerTargetHeight = 250.0;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();

        DeviceNameBox.Text = _engine.DeviceName;
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();

        _motionHost = new ForegroundMotionHost(this);
        _motionHost.TierChanged += OnRenderTierChanged;
        _motionHost.RegisterFrameListener(OnForegroundFrame);

        _engine.StateUpdated += () => Dispatcher.BeginInvoke(() =>
        {
            if (!_isVisualSuspended)
                RefreshUI();
        });

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _uiTimer.Tick += (_, _) =>
        {
            if (_isVisualSuspended) return;
            var now = ProtocolJson.NowMillis();
            bool snap = _motionHost.CurrentTier != RenderTier.ForegroundActive;
            foreach (var card in _cards.Values)
                card.TickTimeline(now, snap);
        };

        SetupTrayIcon();
        _ = StartEngineOnceAsync();

        if (startMinimized)
        {
            WindowState = WindowState.Minimized;
            ShowInTaskbar = true;
            Hide();
            SuspendBackgroundVisuals();
        }
        else
        {
            _uiTimer.Start();
            _motionHost.RefreshTier();
        }
    }

    private async Task StartEngineOnceAsync()
    {
        if (_engineStarted) return;
        _engineStarted = true;
        if (!_isVisualSuspended) RefreshUI();
        await _engine.StartAsync();
        if (!_isVisualSuspended) RefreshUI();
    }

    private void OnRenderTierChanged(RenderTier tier)
    {
        switch (tier)
        {
            case RenderTier.SuspendedHidden:
                SuspendBackgroundVisuals();
                break;

            case RenderTier.VisibleInactive:
                ResumeVisualsIfNeeded();
                _uiTimer.Interval = TimeSpan.FromMilliseconds(1000);
                if (!_uiTimer.IsEnabled) _uiTimer.Start();
                ScanIconRotate.Angle = 0;
                RefreshUI();
                break;

            case RenderTier.ForegroundActive:
                ResumeVisualsIfNeeded();
                _uiTimer.Interval = TimeSpan.FromMilliseconds(500);
                if (!_uiTimer.IsEnabled) _uiTimer.Start();
                RefreshUI();
                break;
        }
    }

    private void SuspendBackgroundVisuals()
    {
        if (_isVisualSuspended) return;
        _isVisualSuspended = true;
        _uiTimer.Stop();
        PlayersContainer.Children.Clear();
        _cards.Clear();
        ScanIconRotate.Angle = 0;
    }

    private void ResumeVisualsIfNeeded()
    {
        if (!_isVisualSuspended) return;
        _isVisualSuspended = false;
        RefreshUI();
    }

    private void OnForegroundFrame(double timeSec, double dt)
    {
        if (_isVisualSuspended) return;

        if (_engine.IsScanning)
        {
            _scanAngle = (_scanAngle + dt * 300.0) % 360.0;
            ScanIconRotate.Angle = _scanAngle;
        }
        else if (Math.Abs(_scanAngle) > 0.5)
        {
            _scanAngle *= Math.Exp(-14.0 * dt);
            if (_scanAngle < 0.5) _scanAngle = 0;
            ScanIconRotate.Angle = _scanAngle;
        }

        // Smooth interruption-safe 60fps damped reveal/collapse for Preferences Drawer
        double targetDrawer = _drawerOpen ? 1.0 : 0.0;
        double drawerDiff = targetDrawer - _drawerProgress;
        if (Math.Abs(drawerDiff) > 0.002)
        {
            _drawerProgress += drawerDiff * (1.0 - Math.Exp(-13.5 * dt));
            if (Math.Abs(targetDrawer - _drawerProgress) <= 0.002)
                _drawerProgress = targetDrawer;
            ApplyDrawerVisual(_drawerProgress);
        }

        foreach (var card in _cards.Values)
            card.StepForegroundFrame(timeSec, dt);
    }

    private void SetupTrayIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            System.Drawing.Icon? appIcon = !string.IsNullOrEmpty(exePath) ? System.Drawing.Icon.ExtractAssociatedIcon(exePath) : null;
            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Text = "黑胶聆听室 · 局域网媒体控制",
                Icon = appIcon ?? System.Drawing.SystemIcons.Application,
                Visible = true
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开聆听室", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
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
        _motionHost.RefreshTier();
    }

    private void ExitCompletely()
    {
        _reallyExiting = true;
        _uiTimer.Stop();
        _motionHost.Dispose();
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
            SuspendBackgroundVisuals();
            return;
        }
        base.OnClosing(e);
    }

    private void SettingsToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _drawerOpen = !_drawerOpen;
        if (_drawerOpen)
        {
            double availW = Math.Max(320.0, ActualWidth - 44.0);
            PreferencesDrawer.Measure(new System.Windows.Size(availW, double.PositiveInfinity));
            _drawerTargetHeight = Math.Max(220.0, PreferencesDrawer.DesiredSize.Height);
        }

        SettingsToggleBtn.BorderBrush = OpticalTheme.Brush(_drawerOpen ? OpticalTheme.TerracottaHex : "#DCD3C3");
        SettingsIconPath.Stroke = OpticalTheme.Brush(_drawerOpen ? OpticalTheme.TerracottaHex : OpticalTheme.InkPrimaryHex);

        if (_motionHost.CurrentTier != RenderTier.ForegroundActive)
        {
            _drawerProgress = _drawerOpen ? 1.0 : 0.0;
            ApplyDrawerVisual(_drawerProgress);
        }
    }

    private void ApplyDrawerVisual(double progress)
    {
        double p = Math.Clamp(progress, 0.0, 1.0);
        if (p >= 0.995 && _drawerOpen)
        {
            PreferencesDrawerHost.ClipToBounds = false;
            PreferencesDrawerHost.Height = double.NaN;
            PreferencesDrawerHost.Opacity = 1.0;
            PreferencesDrawerSlide.Y = 0.0;
            PreferencesDrawerHost.IsHitTestVisible = true;
        }
        else
        {
            PreferencesDrawerHost.ClipToBounds = true;
            PreferencesDrawerHost.Height = p * _drawerTargetHeight;
            PreferencesDrawerHost.Opacity = Math.Clamp((p - 0.06) / 0.94, 0.0, 1.0);
            PreferencesDrawerSlide.Y = -10.0 * (1.0 - p);
            PreferencesDrawerHost.IsHitTestVisible = p > 0.85;
        }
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
        if (_isVisualSuspended) return;

        var peers = _engine.GetNearbyPeersSnapshot();
        HeaderTitleText.Text = _engine.DeviceName;
        LanSummaryText.Text = peers.Count > 0
            ? $"{_engine.DisplayedLanName}  ·  {1 + peers.Count} 台在线"
            : $"{_engine.DisplayedLanName}  ·  仅本机";

        ScanBtn.BorderBrush = OpticalTheme.Brush(_engine.IsScanning ? OpticalTheme.TerracottaHex : "#DCD3C3");
        ScanIconPath.Stroke = OpticalTheme.Brush(_engine.IsScanning ? OpticalTheme.TerracottaHex : OpticalTheme.InkPrimaryHex);

        var desired = new List<(string id, string alias, string platform, string subTag, PlayerState player, List<PlayerState> sources)>
        {
            (_engine.DeviceId, _engine.DeviceName, "windows", "本机", _engine.GetLocalPlayerSnapshot(), _engine.GetLocalSourcesSnapshot())
        };
        foreach (var p in peers)
        {
            var tag = string.IsNullOrEmpty(p.Ip) ? "局域网" : p.Ip;
            desired.Add((p.DeviceId, p.Alias, p.Platform, tag, p.Player, p.Sources));
        }

        var desiredIds = desired.Select(d => d.id).ToHashSet();
        var toRemove = _cards.Keys.Where(k => !desiredIds.Contains(k)).ToList();
        foreach (var id in toRemove)
        {
            PlayersContainer.Children.Remove(_cards[id].Root);
            _cards.Remove(id);
        }

        var now = ProtocolJson.NowMillis();
        bool snap = _motionHost.CurrentTier != RenderTier.ForegroundActive;
        var oatStyle = (Style)FindResource("OatKeycapButtonStyle");
        var heroStyle = (Style)FindResource("HeroKeycapButtonStyle");

        foreach (var item in desired)
        {
            if (!_cards.TryGetValue(item.id, out var card))
            {
                var targetId = item.id;
                card = new PlayerDeckCard(
                    oatStyle,
                    heroStyle,
                    (action, pos, sourceId) => _engine.SendCommand(targetId, action, pos, sourceId));
                _cards[targetId] = card;
                PlayersContainer.Children.Add(card.Root);
            }
            card.Update(item.alias, item.platform, item.subTag, item.player, item.sources, now, snap);
        }
    }
}
