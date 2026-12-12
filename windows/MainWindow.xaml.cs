using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LanMediaController.Models;
using LanMediaController.Services;
using LanMediaController.UI;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace LanMediaController;

public partial class MainWindow : Window
{
    private readonly SyncEngine _engine = new();
    private readonly ForegroundMotionHost _motion;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private System.Windows.Forms.NotifyIcon? _tray;
    private bool _exiting;
    private bool _updating;
    private bool _started;
    private int _queued;
    private string? _selectedId;
    private IInputElement? _previousFocus;

    private sealed record DeviceRow(string Id, string Name, string Detail, string Icon, Visibility Playing, string Address);

    public MainWindow()
    {
        InitializeComponent();
        _motion = new ForegroundMotionHost(this);
        _motion.TierChanged += OnTierChanged;
        _clock.Tick += (_, _) => Deck.Tick(ProtocolJson.NowMillis());
        Deck.Command += (action, value, source) =>
        {
            if (_selectedId != null) _engine.SendCommand(_selectedId, action, value, source);
        };
        Deck.MotionChanged += SyncMotion;
    }

    internal void Start(bool minimized)
    {
        _started = true;
        CreateTray();
        _engine.StateUpdated += QueueRefresh;
        _ = _engine.StartAsync();
        DeviceNameBox.Text = _engine.DeviceName;
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();
        if (!minimized || _tray == null) Show();
    }

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _queued, 1) != 0 || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Interlocked.Exchange(ref _queued, 0);
            Refresh();
        });
    }

    private void Refresh()
    {
        if (!_started || _exiting || _motion.CurrentTier == RenderTier.SuspendedHidden) return;
        var devices = _engine.GetNearbyPeersSnapshot();
        devices.Insert(0, _engine.GetLocalDeviceSnapshot());
        Present(devices, _engine.NetworkLabel, _engine.LocalIp, _engine.IsScanning);
    }

    internal void Present(IReadOnlyList<DeviceRecord> devices, string network, string address, bool scanning)
    {
        var selected = devices.FirstOrDefault(d => d.DeviceId == _selectedId) ?? devices[0];
        _selectedId = selected.DeviceId;
        var rows = devices.Select((d, i) => new DeviceRow(d.DeviceId, d.Alias,
            (i == 0 ? "本机  ·  " : "") + ProtocolJson.PlatformDisplayName(d.Platform),
            d.Platform is "ios" or "android" ? "\uE8EA" : "\uE7F4",
            d.Player.IsPlaying || d.Sources.Any(s => s.IsPlaying) ? Visibility.Visible : Visibility.Collapsed,
            i == 0 ? address : d.Ip)).ToList();
        _updating = true;
        if (!Devices.Items.Cast<DeviceRow>().SequenceEqual(rows)) Devices.ItemsSource = rows;
        Devices.SelectedIndex = rows.FindIndex(d => d.Id == _selectedId);
        _updating = false;
        CompactName.Text = selected.Alias;
        DeviceCount.Text = scanning ? "正在查找设备…" : $"播放设备   {devices.Count}";
        CompactName.ToolTip = scanning ? "正在查找设备…" : selected.Alias;
        ScanBtn.IsEnabled = !scanning;
        NetworkLight.Opacity = address.Length == 0 ? 0.35 : 1;
        NetworkName.Text = network;
        LocalAddress.Text = address.Length == 0 ? "—" : address;
        AddressHint.Text = address.Length == 0 ? "请先接入局域网，再输入对方的 IPv4 地址。"
            : $"本机 IP 为 {address}，请在下方输入对方的 IP。";
        Deck.UpdatePlayer(selected, _motion.CurrentTier != RenderTier.ForegroundActive);
        SyncMotion();
    }

    private void OnTierChanged(RenderTier tier)
    {
        if (tier == RenderTier.SuspendedHidden)
        {
            _clock.Stop();
            Deck.CancelSeek();
            return;
        }
        _clock.Start();
        Refresh();
    }

    private void SyncMotion()
    {
        if (Deck.NeedsAnimation && SettingsSheet.Visibility != Visibility.Visible)
            _motion.RegisterFrameListener(Animate);
        else
            _motion.UnregisterFrameListener(Animate);
    }

    private void Animate(double time, double dt)
    {
        Deck.StepFrame(dt);
        if (!Deck.NeedsAnimation) SyncMotion();
    }

    private void OnResize(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 730;
        Sidebar.Padding = e.NewSize.Height < 510 ? new Thickness(17, 14, 17, 12) : new Thickness(17, 28, 17, 18);
        double roomWidth = e.NewSize.Width - (narrow ? 38 : Sidebar.Width + 64);
        Deck.MaxHeight = Math.Clamp(roomWidth * 0.62 + 238, 410, 760);
        Deck.MaxWidth = Math.Clamp((e.NewSize.Height - (narrow ? 306 : 250)) * 2.5, 380, 840);
        Sidebar.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        CompactBar.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        Deck.Margin = narrow || e.NewSize.Height < 550 ? new Thickness(19, 8, 19, 12) : new Thickness(32, 20, 32, 26);
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Devices.SelectedItem is not DeviceRow row) return;
        _selectedId = row.Id;
        Refresh();
    }

    private void PickDevice(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (DeviceRow device in Devices.Items)
        {
            var item = new MenuItem { Header = $"{device.Name}  ·  {device.Detail}", IsChecked = device.Id == _selectedId };
            item.Click += (_, _) => { _selectedId = device.Id; Refresh(); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private async void ScanBtn_Click(object sender, RoutedEventArgs e) => await _engine.ScanNearbyDevicesAsync();
    private void OpenSettings(object sender, RoutedEventArgs e) => ShowSettings(false);
    private void OpenConnection(object sender, RoutedEventArgs e) => ShowSettings(true);

    private void ShowSettings(bool connection)
    {
        _previousFocus = Keyboard.FocusedElement;
        SettingsStatus.Text = "";
        if (ConnectIpBtn.IsEnabled) ConnectStatus.Text = "例如 192.168.1.12";
        SettingsSheet.Visibility = Visibility.Visible;
        SyncMotion();
        var box = connection ? ManualIpBox : DeviceNameBox;
        box.Focus();
        box.SelectAll();
    }

    private void DismissSheet(object sender, MouseButtonEventArgs e) => CloseSettings(sender, e);
    private void CloseSettings(object sender, RoutedEventArgs e)
    {
        SettingsSheet.Visibility = Visibility.Collapsed;
        Keyboard.Focus(_previousFocus);
        SyncMotion();
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SettingsSheet.IsVisible)
        {
            CloseSettings(sender, e);
            e.Handled = true;
        }
    }

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (sender == DeviceNameBox) SaveName(sender, e);
        else ConnectIp(sender, e);
    }

    private void SaveName(object sender, RoutedEventArgs e)
    {
        var name = DeviceNameBox.Text.Trim();
        if (name.Length == 0) { SettingsStatus.Text = "本机名称不能为空"; return; }
        DeviceNameBox.Text = name;
        SettingsStatus.Text = _engine.SaveDeviceName(name) ? "已保存本机名称" : "无法保存，请检查配置目录的写入权限";
    }

    private void ToggleAutoStart(object sender, RoutedEventArgs e)
    {
        var ok = AutoStartManager.SetEnabled(AutoStartCheck.IsChecked == true);
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();
        SettingsStatus.Text = ok ? "已更新启动设置" : "无法修改启动设置";
    }

    private async void ConnectIp(object sender, RoutedEventArgs e)
    {
        if (!ConnectIpBtn.IsEnabled) return;
        var address = ManualIpBox.Text.Trim();
        if (!SyncEngine.IsPeerAddress(address) || address == _engine.LocalIp)
        {
            ConnectStatus.Text = "请填写另一台设备的 IPv4 地址";
            return;
        }
        ConnectIpBtn.IsEnabled = false;
        ManualIpBox.IsReadOnly = true;
        ConnectStatus.Text = "正在连接…";
        try
        {
            var connected = await _engine.ConnectManualIpAsync(address);
            ConnectStatus.Text = connected ? "已连接，可在设备列表中切换" : "对方未响应，请检查地址和网络";
            if (connected) ManualIpBox.Clear();
        }
        finally
        {
            ConnectIpBtn.IsEnabled = true;
            ManualIpBox.IsReadOnly = false;
        }
    }

    private void CreateTray()
    {
        try
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开聆听室", null, (_, _) => RestoreWindow());
            menu.Items.Add("扫描附近设备", null, (_, _) => _ = _engine.ScanNearbyDevicesAsync());
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("退出程序", null, (_, _) =>
            {
                _exiting = true;
                System.Windows.Application.Current.Shutdown();
            });
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "黑胶聆听室 · 局域网媒体控制",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (_, _) => RestoreWindow();
        }
        catch { _tray = null; }
    }

    internal void RestoreWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting && _tray != null)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _exiting = true;
        _clock.Stop();
        _motion.Dispose();
        _tray?.Dispose();
        _engine.StateUpdated -= QueueRefresh;
        _engine.Dispose();
        base.OnClosed(e);
    }
}
