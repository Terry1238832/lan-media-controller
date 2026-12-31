using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using PlacementMode = System.Windows.Controls.Primitives.PlacementMode;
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
    private ControlHubOverlay? _hub;
    private TrayQuickFlyout? _trayFlyout;
    private bool _exiting;
    private bool _updating;
    private bool _started;
    private int _queued;
    private string? _selectedId;
    private IInputElement? _previousFocus;

    private sealed record DeviceRow(string Id, string Name, string Detail, string Icon, Visibility Playing, string Address);


    private readonly Soundscape _ambience = new();
    private readonly DispatcherTimer _alarm = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _controls = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly List<Button> _tiles = new();
    private bool _mini, _focus, _preferRoom;
    private Rect _normal;
    private WindowState _restoreState;
    private double _dt;
    private long _until;
    private string _alarmDevice = "", _alarmSource = "";
    private static string OptionsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LanMediaController", "landscape.json");
    private sealed record PreferencesData(int Scene, double Volume, bool Static);

    public MainWindow()
    {
        InitializeComponent();
        _motion = new ForegroundMotionHost(this);
        _motion.TierChanged += OnTierChanged;
        _clock.Tick += (_, _) =>
        {
            if (Deck.Active.SourceId == Soundscape.Id && _ambience.Playing) Refresh();
            else Deck.Tick(ProtocolJson.NowMillis());
        };
        _alarm.Tick += (_, _) => CheckAlarm();
        _dismiss.Tick += (_, _) => { _dismiss.Stop(); Notice.Visibility = Visibility.Collapsed; };
        _controls.Tick += (_, _) => { _controls.Stop(); if (_focus) LeaveFocus.Visibility = Visibility.Hidden; };
        Deck.Command += RouteCommand;
        Deck.PositionChanged += FollowBoat;
        Deck.MotionChanged += Refresh;
        Deck.SystemRequested += () =>
        {
            _ambience.Pause();
            _preferRoom = false;
            Refresh();
        };
        Deck.DevicesRequested += () => ShowPanel(DevicePanel, "播放设备");
        Deck.TimerRequested += ChooseAlarm;
        Deck.FocusRequested += () => ToggleFocus(this, new RoutedEventArgs());
        _ambience.Changed += Refresh;
        _ambience.Failed += error => Toast("无法播放本地声景，请检查音频输出");
        StateChanged += (_, _) => MaxBtn.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        BuildScenes();
        Loudness.Value = .38;
    }

    private void BuildScenes()
    {
        var files = new[] { "Amber", "Polar", "Blue" };
        for (int i = 0; i < files.Length; i++)
        {
            int index = i;
            var surface = new Border
            {
                CornerRadius = new CornerRadius(10),
                Height = 78,
                Background = new ImageBrush(new BitmapImage(new Uri(
                    $"pack://application:,,,/LanMediaController;component/Scenes/{files[i]}.jpg")))
                { Stretch = Stretch.UniformToFill },
                Child = new Border
                {
                    CornerRadius = new CornerRadius(10),
                    Background = new LinearGradientBrush(System.Windows.Media.Color.FromArgb(184, 6, 11, 32), Colors.Transparent, 0),
                    Child = new TextBlock
                    {
                        Text = Soundscape.Names[i],
                        FontSize = 16,
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(16, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            };
            var tile = new Button
            {
                Content = surface,
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 6),
                BorderThickness = new Thickness(2),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch
            };
            surface.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            System.Windows.Automation.AutomationProperties.SetName(tile, Soundscape.Names[i]);
            tile.Click += (_, _) => ChangeScene(index);
            _tiles.Add(tile);
            Choices.Children.Add(tile);
        }
        ChangeScene(0);
    }

    internal void ChangeScene(int index)
    {
        if (index < 0 || index >= _tiles.Count) return;
        Landscape.ChangeScene(index);
        SceneName.Text = Coast.Names[index];
        for (int i = 0; i < _tiles.Count; i++) _tiles[i].BorderBrush = i == index ? System.Windows.Media.Brushes.PeachPuff : System.Windows.Media.Brushes.Transparent;
        Listen.Content = "播放  ·  " + Soundscape.Artists[index];
        if (!_ambience.Playing && !_preferRoom) _ambience.Select(index);
        Refresh();
    }

    private void LoadPreferences()
    {
        try
        {
            if (!File.Exists(OptionsFile)) return;
            var prefs = JsonSerializer.Deserialize<PreferencesData>(File.ReadAllText(OptionsFile));
            if (prefs == null) return;
            Still.IsChecked = prefs.Static;
            Loudness.Value = Math.Clamp(prefs.Volume, 0, 1);
            ChangeScene(prefs.Scene);
        }
        catch (IOException) { }
        catch (JsonException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SavePreferences()
    {
        if (!_started) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
            File.WriteAllText(OptionsFile, JsonSerializer.Serialize(new PreferencesData(
                Landscape.StyleIndex, Loudness.Value, Still.IsChecked == true)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("无法保存界面设置"); }
    }

    internal void Start(bool minimized)
    {
        LoadPreferences();
        _started = true;
        CreateTray();
        _engine.StateUpdated += QueueRefresh;
        _ = _engine.StartAsync();
        DeviceNameBox.Text = _engine.DeviceName;
        AutoStartCheck.IsChecked = AutoStartManager.IsEnabled();
        AllowRemotePowerCheck.IsChecked = _engine.AllowRemotePower;
        AllowRemoteProcessCheck.IsChecked = _engine.AllowRemoteProcess;
        AllowRemoteScreenCheck.IsChecked = _engine.AllowRemoteScreen;
        AutoClipboardSyncCheck.IsChecked = _engine.AutoClipboardSync;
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
        if (_selectedId != selected.DeviceId && _ambience.Playing) _ambience.Pause();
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
        DeviceCount.Text = scanning ? "正在查找设备…" : $"在线设备   {devices.Count}";
        ScanBtn.IsEnabled = !scanning;
        NetworkLight.Opacity = address.Length == 0 ? 0.35 : 1;
        NetworkName.Text = network;
        LocalAddress.Text = address.Length == 0 ? "—" : address;
        AddressHint.Text = "请输入另一台设备的 IPv4 地址。";
        var view = selected;
        Deck.HasSystemSources = false;
        if (selected.DeviceId == devices[0].DeviceId)
        {
            bool empty = !view.Player.HasMedia && !view.Player.IsPlaying && view.Sources.Count == 0;
            if (empty || _preferRoom)
            {
                view = selected.Snapshot();
                Deck.HasSystemSources = !empty;
                view.Player = _ambience.Current;
                view.Sources = new List<PlayerState> { view.Player };
            }
        }
        Deck.UpdatePlayer(view, _motion.CurrentTier != RenderTier.ForegroundActive);
        if (Deck.Active.SourceId == Soundscape.Id && !_ambience.Playing)
            Deck.Status.Text = Deck.Active.Position > .1 ? "已暂停" : "待播放";
        if (_until > 0 && (_alarmDevice != _selectedId || _alarmSource != Deck.Active.SourceId))
        {
            StopAlarm();
            Toast("已切换设备或音源，定时暂停已取消");
        }
        _hub?.RefreshDevices();
        SyncMotion();
    }

    private void RouteCommand(string action, double value, string source)
    {
        if (source != Soundscape.Id || _selectedId != _engine.DeviceId)
        {
            if (_selectedId != null) _engine.SendCommand(_selectedId, action, value, source);
            return;
        }
        _preferRoom = true;
        switch (action)
        {
            case "pause": _ambience.Pause(); break;
            case "seek": _ = _ambience.PlayAsync(value); break;
            case "prev":
            case "next":
                int next = (_ambience.Index + (action == "next" ? 1 : 2)) % 3;
                _ambience.Select(next);
                ChangeScene(next);
                _ = _ambience.PlayAsync();
                break;
            case "play": _ = _ambience.PlayAsync(); break;
        }
        Refresh();
    }

    private void ReturnToMedia(object sender, RoutedEventArgs e)
    {
        _ambience.Pause();
        _preferRoom = false;
        _ambience.Select(Landscape.StyleIndex);
        CloseSettings(sender, e);
        Refresh();
    }

    private void ListenHere(object sender, RoutedEventArgs e)
    {
        _selectedId = _engine.DeviceId;
        _preferRoom = true;
        _ambience.Select(Landscape.StyleIndex);
        _ = _ambience.PlayAsync();
        CloseSettings(sender, e);
        Refresh();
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
        if (Still.IsChecked != true && !_mini && SettingsSheet.Visibility != Visibility.Visible && HubHost.Visibility != Visibility.Visible)
            _motion.RegisterFrameListener(Animate);
        else
            _motion.UnregisterFrameListener(Animate);
    }

    private void Animate(double time, double dt)
    {
        _dt += dt;
        if (_dt < (Deck.Active.IsPlaying ? .032 : .064)) return;
        Landscape.Advance(_dt, Deck.Active.IsPlaying);
        _dt = 0;
    }

    private double _grabOffset, _grabStart;
    private bool _moved;
    private void FollowBoat(double ratio)
    {
        Landscape.Dragging = Deck.Sailing;
        Landscape.SetPosition(ratio);
        var center = Landscape.BoatCenter;
        double side = Math.Clamp(Math.Min(ActualWidth, ActualHeight) * .09, 28, 90);
        SailHandle.Width = SailHandle.Height = side;
        Canvas.SetLeft(SailHandle, center.X - side * .5);
        Canvas.SetTop(SailHandle, center.Y - side * .5);
        SailHandle.Visibility = !_mini && Deck.Active.Duration > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!Deck.Sailing && SailHandle.IsMouseCaptured) SailHandle.ReleaseMouseCapture();
    }

    private void GrabBoat(object sender, MouseButtonEventArgs e)
    {
        if (!SailHandle.CaptureMouse()) return;
        _moved = false;
        _grabStart = e.GetPosition(Landscape).X;
        _grabOffset = _grabStart - Landscape.BoatCenter.X;
        Deck.Sail(Coast.ProgressAt(Landscape.BoatCenter.X, Landscape.ActualWidth));
        e.Handled = true;
    }

    private void DropBoat(object sender, MouseButtonEventArgs e)
    {
        Deck.EndSail(_moved);
        Landscape.Dragging = false;
        SailHandle.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void ReleaseBoat(object sender, MouseEventArgs e)
    {
        Deck.EndSail(false);
        Landscape.Dragging = false;
        Landscape.SetPosition(Coast.ProgressAt(Landscape.BoatCenter.X, Landscape.ActualWidth));
    }

    private void OnPointer(object sender, MouseEventArgs e)
    {
        if (_focus)
        {
            LeaveFocus.Visibility = Visibility.Visible;
            _controls.Stop();
            _controls.Start();
        }
        if (Deck.Sailing)
        {
            double x = e.GetPosition(Landscape).X;
            _moved |= Math.Abs(x - _grabStart) > 2;
            Deck.Sail(Coast.ProgressAt(x - _grabOffset, Landscape.ActualWidth));
        }
        if (!_mini && ActualWidth > 0) Landscape.Look(e.GetPosition(this).X / ActualWidth * 2 - 1);
    }

    private void OnResize(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        bool narrow = width < 686;
        Header.Margin = new Thickness(narrow ? 16 : 30, 0, 10, 0);
        Header.Height = _mini ? 38 : narrow ? 52 : 68;
        SceneName.Visibility = SceneCaret.Visibility = HubLabel.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Divider.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        Brand.Visibility = HubBtn.Visibility = SceneBtn.Visibility = Options.Visibility = MaxBtn.Visibility = _mini ? Visibility.Collapsed : Visibility.Visible;
        Drawer.Width = Math.Min(392, Math.Max(280, width - 24));
        Deck.SizeDeck(width, e.NewSize.Height, _mini);
        Deck.Tick(ProtocolJson.NowMillis());
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || Devices.SelectedItem is not DeviceRow row) return;
        UseDevice(row);
    }

    private void UseDevice(DeviceRow row)
    {
        _ambience.Pause();
        _preferRoom = false;
        _ambience.Select(Landscape.StyleIndex);
        _selectedId = row.Id;
        CloseSettings(this, new RoutedEventArgs());
        Refresh();
    }

    private void PickCurrent(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(Devices, origin) is ListBoxItem { Content: DeviceRow row } && row.Id == _selectedId)
            UseDevice(row);
    }

    private async void ScanBtn_Click(object sender, RoutedEventArgs e) => await _engine.ScanNearbyDevicesAsync();
    private void OpenSettings(object sender, RoutedEventArgs e) => ShowPanel(Preferences, "设置");
    private void ShowScenes(object sender, RoutedEventArgs e) => ShowPanel(ScenePanel, "风景与声景");
    private void OpenControlHub(object sender, RoutedEventArgs e) => OpenControlHubFor(_selectedId);

    internal ControlHubOverlay? ControlHub => _hub;

    internal void OpenControlHubFor(string? targetDeviceId = null, string? tab = null)
    {
        if (_mini) ToggleMini(this, new RoutedEventArgs());
        if (_focus) ToggleFocus(this, new RoutedEventArgs());
        SettingsSheet.Visibility = Visibility.Collapsed;
        if (_hub == null)
        {
            _hub = new ControlHubOverlay(_engine, CloseControlHub, Toast);
            HubHost.Content = _hub;
        }
        HubHost.Visibility = Visibility.Visible;
        _hub.Open(targetDeviceId ?? _selectedId, tab);
        SyncMotion();
    }

    private void CloseControlHub()
    {
        HubHost.Visibility = Visibility.Collapsed;
        SyncMotion();
    }
    private void SetStill(object sender, RoutedEventArgs e) => SyncMotion();
    private void AdjustVolume(object sender, RoutedPropertyChangedEventArgs<double> e) => _ambience.Volume = e.NewValue;
    private void ShowPanel(FrameworkElement panel, string title)
    {
        _previousFocus = Keyboard.FocusedElement;
        SettingsStatus.Text = "";
        if (ConnectIpBtn.IsEnabled) ConnectStatus.Text = "例如 192.168.1.12";
        PanelTitle.Text = title;
        foreach (var page in new FrameworkElement[] { Preferences, DevicePanel, ScenePanel })
            page.Visibility = page == panel ? Visibility.Visible : Visibility.Collapsed;
        PanelScroll.ScrollToTop();
        BackToMedia.Visibility = _preferRoom ? Visibility.Visible : Visibility.Collapsed;
        SettingsSheet.Visibility = Visibility.Visible;
        Dismiss.Focus();
        SyncMotion();
    }

    private void DismissSheet(object sender, MouseButtonEventArgs e) => CloseSettings(sender, e);
    private void CloseSettings(object sender, RoutedEventArgs e)
    {
        SettingsSheet.Visibility = Visibility.Collapsed;
        Keyboard.Focus(_previousFocus);
        SavePreferences();
        SyncMotion();
    }

    private void Toast(string text)
    {
        _dismiss.Stop();
        Message.Text = text;
        Notice.Visibility = Visibility.Visible;
        _dismiss.Start();
    }

    private void ChooseAlarm()
    {
        var menu = Flyout.Create(Deck.TimerBtn, PlacementMode.Top);
        foreach (int minutes in new[] { 5, 15, 30, 45, 60, 90, 0 })
        {
            var item = new MenuItem { Header = minutes > 0 ? $"{minutes} 分钟后暂停" : "取消定时", IsEnabled = minutes > 0 ? _selectedId != null : _until > 0 };
            item.Click += (_, _) =>
            {
                if (minutes == 0) { StopAlarm(); return; }
                ArmAlarm(TimeSpan.FromMinutes(minutes));
                Toast($"{minutes} 分钟后暂停当前音源");
            };
            Flyout.Add(menu, item);
        }
        menu.IsOpen = true;
    }

    internal void ArmAlarm(TimeSpan time)
    {
        _until = Environment.TickCount64 + (long)time.TotalMilliseconds;
        _alarmDevice = _selectedId ?? "";
        _alarmSource = Deck.Active.SourceId;
        _alarm.Start();
        CheckAlarm();
    }

    private void StopAlarm()
    {
        _alarm.Stop();
        _until = 0;
        Deck.TimerText.Text = "";
        Deck.TimerBtn.ToolTip = "定时暂停";
        Deck.TimerBtn.Foreground = System.Windows.Media.Brushes.White;
    }

    private void CheckAlarm()
    {
        var left = TimeSpan.FromMilliseconds(_until - Environment.TickCount64);
        if (left > TimeSpan.Zero)
        {
            Deck.TimerText.Text = $"{(int)left.TotalMinutes:D2}:{left.Seconds:D2}";
            Deck.TimerBtn.ToolTip = "剩余 " + Deck.TimerText.Text;
            Deck.TimerBtn.Foreground = System.Windows.Media.Brushes.PeachPuff;
            return;
        }
        StopAlarm();
        if (_alarmDevice != _selectedId || _alarmSource != Deck.Active.SourceId) return;
        if (_alarmSource == Soundscape.Id)
        {
            _ambience.Pause();
            Refresh();
            return;
        }
        var device = _alarmDevice == _engine.DeviceId ? _engine.GetLocalDeviceSnapshot()
            : _engine.GetNearbyPeersSnapshot().FirstOrDefault(p => p.DeviceId == _alarmDevice);
        var player = device?.Sources.FirstOrDefault(s => s.SourceId == _alarmSource) ?? device?.Player;
        if (player?.SourceId == _alarmSource && player.IsPlaying) RouteCommand("pause", 0, _alarmSource);
    }

    private void MinimizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeWindow(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void HideWindow(object sender, RoutedEventArgs e) => Close();
    private void ExitProgram(object sender, RoutedEventArgs e)
    {
        _exiting = true;
        System.Windows.Application.Current.Shutdown();
    }

    private void ToggleMini(object sender, RoutedEventArgs e)
    {
        if (_focus) ToggleFocus(sender, e);
        _mini = !_mini;
        MiniShade.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
        if (_mini)
        {
            _restoreState = WindowState;
            _normal = WindowState == WindowState.Normal && double.IsFinite(Left) && double.IsFinite(Top) ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            WindowState = WindowState.Normal;
            MinWidth = 380; MinHeight = 162; Width = 434; Height = 162;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            MiniBtn.Content = "\uE8A9";
            MiniBtn.ToolTip = "还原窗口 (Ctrl+M)";
        }
        else
        {
            Topmost = false;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 408; MinHeight = 454;
            if (!_normal.IsEmpty)
            {
                Width = _normal.Width; Height = _normal.Height; Left = _normal.Left; Top = _normal.Top;
            }
            WindowState = _restoreState;
            MiniBtn.Content = "\uE8A7";
            MiniBtn.ToolTip = "迷你播放器 (Ctrl+M)";
        }
        SyncMotion();
    }

    private void ToggleFocus(object sender, RoutedEventArgs e)
    {
        if (_mini) ToggleMini(sender, e);
        _focus = !_focus;
        Header.Visibility = Deck.Visibility = Shading.Visibility = Legibility.Visibility = _focus ? Visibility.Collapsed : Visibility.Visible;
        LeaveFocus.Visibility = _focus ? Visibility.Visible : Visibility.Collapsed;
        if (_focus)
        {
            _restoreState = WindowState;
            WindowState = WindowState.Maximized;
            _controls.Start();
        }
        else
        {
            _controls.Stop();
            WindowState = _restoreState;
        }
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Deck.Sailing) { Deck.CancelSeek(); e.Handled = true; return; }
        if (HubHost.Visibility == Visibility.Visible)
        {
            if (_hub != null && _hub.IsCapturingRemoteInput) return;
            if (e.Key == Key.Escape || (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control))
            {
                _hub?.Close();
                e.Handled = true;
            }
            return;
        }
        if (SettingsSheet.IsVisible)
        {
            if (e.Key == Key.Escape) { CloseSettings(sender, e); e.Handled = true; }
            return;
        }
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) OpenControlHub(sender, e);
        else if (e.Key == Key.Escape && _focus || e.Key == Key.F11) ToggleFocus(sender, e);
        else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control || e.Key == Key.Escape && _mini) ToggleMini(sender, e);
        else if (e.Key == Key.Space && e.OriginalSource is not Button) Deck.PlayPause();
        else if (e.Key is Key.Left or Key.Right && e.OriginalSource is not Slider) Deck.Jump(e.Key == Key.Left ? -15 : 15);
        else return;
        e.Handled = true;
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

    private void ToggleRemotePower(object sender, RoutedEventArgs e)
    {
        var allowed = AllowRemotePowerCheck.IsChecked == true;
        var ok = _engine.SaveAllowRemotePower(allowed);
        AllowRemotePowerCheck.IsChecked = _engine.AllowRemotePower;
        SettingsStatus.Text = ok ? (allowed ? "已允许远程控制睡眠/重启/关机" : "已禁止远程控制睡眠/重启/关机") : "无法保存权限设置";
    }

    private void ToggleRemoteProcess(object sender, RoutedEventArgs e)
    {
        var allowed = AllowRemoteProcessCheck.IsChecked == true;
        var ok = _engine.SaveAllowRemoteProcess(allowed);
        AllowRemoteProcessCheck.IsChecked = _engine.AllowRemoteProcess;
        SettingsStatus.Text = ok ? (allowed ? "已允许远程结束进程与启动应用" : "已禁止远程结束进程与启动应用") : "无法保存权限设置";
    }

    private void ToggleRemoteScreen(object sender, RoutedEventArgs e)
    {
        var allowed = AllowRemoteScreenCheck.IsChecked == true;
        var ok = _engine.SaveAllowRemoteScreen(allowed);
        AllowRemoteScreenCheck.IsChecked = _engine.AllowRemoteScreen;
        SettingsStatus.Text = ok ? (allowed ? "已允许远程观看屏幕与键鼠操控" : "已禁止远程观看屏幕并断开当前连接") : "无法保存权限设置";
    }

    private void ToggleAutoClipboardSync(object sender, RoutedEventArgs e)
    {
        var enabled = AutoClipboardSyncCheck.IsChecked == true;
        var ok = _engine.SaveAutoClipboardSync(enabled);
        AutoClipboardSyncCheck.IsChecked = _engine.AutoClipboardSync;
        SettingsStatus.Text = ok ? (enabled ? "已开启后台自动剪贴板同步（事件驱动防回环）" : "已关闭后台自动剪贴板同步") : "无法保存同步设置";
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

    private void ToggleTrayFlyout()
    {
        _trayFlyout ??= new TrayQuickFlyout(
            _engine,
            onOpenMain: RestoreWindow,
            onOpenHub: devId =>
            {
                RestoreWindow();
                OpenControlHubFor(devId);
            },
            onExit: () =>
            {
                _exiting = true;
                System.Windows.Application.Current.Shutdown();
            });
        _trayFlyout.ToggleNearTray();
    }

    private void CreateTray()
    {
        try
        {
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("快捷控制浮窗", null, (_, _) => ToggleTrayFlyout());
            menu.Items.Add("打开聚合中控台", null, (_, _) => { RestoreWindow(); OpenControlHubFor(_selectedId); });
            menu.Items.Add("打开声屿主窗口", null, (_, _) => RestoreWindow());
            menu.Items.Add("扫描附近设备", null, (_, _) => _ = _engine.ScanNearbyDevicesAsync());
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("退出程序", null, (_, _) =>
            {
                _exiting = true;
                System.Windows.Application.Current.Shutdown();
            });
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Text = "声屿 · 左键快捷控制 / 右键菜单",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.MouseClick += (_, args) =>
            {
                if (args.Button == System.Windows.Forms.MouseButtons.Left)
                    Dispatcher.BeginInvoke(ToggleTrayFlyout);
            };
            _tray.DoubleClick += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _trayFlyout?.HideFlyout();
                    RestoreWindow();
                });
            };
        }
        catch { _tray = null; }
    }

    internal void RestoreWindow()
    {
        if (_focus) ToggleFocus(this, new RoutedEventArgs());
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
        SavePreferences();
        _ambience.Dispose();
        _alarm.Stop(); _controls.Stop(); _dismiss.Stop();
        _clock.Stop();
        _motion.Dispose();
        _hub?.Close();
        try { _trayFlyout?.Close(); } catch { }
        _tray?.Dispose();
        _engine.StateUpdated -= QueueRefresh;
        _engine.Dispose();
        base.OnClosed(e);
    }
}
