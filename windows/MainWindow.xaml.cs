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
                // Drop timer frequency & snap visuals statically (0 GPU frame callbacks!)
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

    /// <summary>
    /// Completely stops UI timers and unmounts all visual player decks when minimized or hidden in tray,
    /// cutting background GPU/UI memory & CPU load to zero while SyncEngine stays alive for LAN commands.
    /// </summary>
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

    /// <summary>Runs at 60fps ONLY when window is visible and focused in ForegroundActive tier.</summary>
    private void OnForegroundFrame(double timeSec, double dt)
    {
        if (_isVisualSuspended) return;

        if (_engine.IsScanning)
        {
            _scanAngle = (_scanAngle + dt * 320.0) % 360.0;
            ScanIconRotate.Angle = _scanAngle;
        }
        else if (Math.Abs(_scanAngle) > 0.5)
        {
            _scanAngle *= Math.Exp(-14.0 * dt);
            if (_scanAngle < 0.5) _scanAngle = 0;
            ScanIconRotate.Angle = _scanAngle;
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
                Text = "局域网媒体控制",
                Icon = appIcon ?? System.Drawing.SystemIcons.Application,
                Visible = true
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开控制台", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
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
        bool open = PreferencesDrawer.Visibility != Visibility.Visible;
        PreferencesDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SettingsToggleBtn.BorderBrush = OpticalTheme.Brush(open ? OpticalTheme.CobaltHex : OpticalTheme.HairlineHex);
        SettingsIconPath.Stroke = OpticalTheme.Brush(open ? OpticalTheme.CobaltHex : OpticalTheme.InkPrimaryHex);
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

        ScanBtn.BorderBrush = OpticalTheme.Brush(_engine.IsScanning ? OpticalTheme.CobaltHex : OpticalTheme.HairlineHex);
        ScanIconPath.Stroke = OpticalTheme.Brush(_engine.IsScanning ? OpticalTheme.CobaltHex : OpticalTheme.InkPrimaryHex);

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
        bool snap = _motionHost.CurrentTier != RenderTier.ForegroundActive;
        var secondaryStyle = (Style)FindResource("TactileSecondaryButtonStyle");
        var heroStyle = (Style)FindResource("HeroActuatorButtonStyle");

        foreach (var item in desired)
        {
            if (!_cards.TryGetValue(item.id, out var card))
            {
                var targetId = item.id;
                card = new PlayerDeckCard(
                    secondaryStyle,
                    heroStyle,
                    (action, pos) => _engine.SendCommand(targetId, action, pos));
                _cards[targetId] = card;
                PlayersContainer.Children.Add(card.Root);
            }
            card.Update(item.alias, item.platform, item.subTag, item.player, now, snap);
        }
    }
}
