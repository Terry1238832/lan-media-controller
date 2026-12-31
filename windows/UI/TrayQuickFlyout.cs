using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LanMediaController.Models;
using LanMediaController.Services;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace LanMediaController.UI;

/// <summary>
/// Bottom-right system tray quick-control flyout popup (left-click tray icon).
/// Zero background rendering when hidden; auto-dismisses on focus loss or Esc.
/// </summary>
public sealed class TrayQuickFlyout : Window
{
    private readonly SyncEngine _engine;
    private readonly Action _onOpenMain;
    private readonly Action<string> _onOpenHub;
    private readonly Action _onExit;

    private readonly StackPanel _deviceRow = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _trackTitle = new();
    private readonly TextBlock _trackSub = new();
    private readonly TextBlock _playGlyph = new();
    private readonly TextBlock _volPct = new();
    private readonly TextBlock _muteGlyph = new();
    private readonly Slider _volSlider;
    private readonly Grid _quickGrid = new();
    private readonly TextBlock _statusLine = new();

    private string _targetDeviceId = "";
    private bool _masterMuted;
    private bool _keepAwake;
    private bool _isPlaying;
    private string _activeSourceId = "";
    private bool _suppressSlider;
    private long _lastSliderSentMs;
    private long _lastDeactivatedMs;

    public TrayQuickFlyout(SyncEngine engine, Action onOpenMain, Action<string> onOpenHub, Action onExit)
    {
        _engine = engine;
        _onOpenMain = onOpenMain;
        _onOpenHub = onOpenHub;
        _onExit = onExit;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Width = 372;
        SizeToContent = SizeToContent.Height;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
        Foreground = HubUiKit.Solid(HubUiKit.InkPrimary);

        _volSlider = HubUiKit.CreateTactileSlider(0.5, "快速调节目标设备主音量");
        Content = BuildCard();

        Deactivated += (_, _) =>
        {
            _lastDeactivatedMs = ProtocolJson.NowMillis();
            HideFlyout();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                HideFlyout();
                e.Handled = true;
            }
        };
    }

    public void ToggleNearTray()
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }
        // Avoid instant reopen when clicking the tray icon itself caused Deactivated 100ms ago
        if (ProtocolJson.NowMillis() - _lastDeactivatedMs < 240) return;

        if (string.IsNullOrEmpty(_targetDeviceId))
            _targetDeviceId = _engine.DeviceId;

        RefreshDevicesAndMedia();
        Show();
        UpdateLayout();
        PositionBottomRight();
        Activate();
        _ = LoadLiveControlsAsync();
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        Hide();
        if (!string.IsNullOrEmpty(_targetDeviceId))
            _ = _engine.ReleaseLeaseAsync(_targetDeviceId);
    }

    private void PositionBottomRight()
    {
        var work = SystemParameters.WorkArea;
        double h = ActualHeight > 10 ? ActualHeight : 420;
        Left = Math.Max(work.Left + 10, work.Right - Width - 12);
        Top = Math.Max(work.Top + 10, work.Bottom - h - 12);
    }

    private UIElement BuildCard()
    {
        var shell = new Border
        {
            CornerRadius = new CornerRadius(18),
            Background = HubUiKit.Solid(Color.FromArgb(248, 15, 24, 42)),
            BorderBrush = HubUiKit.Solid(Color.FromArgb(56, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(4)
        };

        var root = new StackPanel();

        // Header
        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var brand = new StackPanel();
        brand.Children.Add(new TextBlock
        {
            Text = "声屿 · 快捷控制",
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            Foreground = HubUiKit.Solid(HubUiKit.InkPrimary)
        });
        _statusLine.FontSize = 11.5;
        _statusLine.Foreground = HubUiKit.Solid(HubUiKit.InkSecondary);
        _statusLine.Text = "点击外部或 Esc 收起 · 零后台渲染";
        brand.Children.Add(_statusLine);

        var openHubBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "完整中控台", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.AccentAmber), HorizontalAlignment = HorizontalAlignment.Center },
            HubUiKit.AccentAmberSoft, Color.FromArgb(68, 233, 152, 83), Color.FromArgb(96, 233, 152, 83), HubUiKit.AccentAmber,
            cornerRadius: 10, padding: new Thickness(10, 6, 10, 6), minHeight: 34, tooltip: "打开包含分应用混音、任务管理、多屏亮度与电源控制的完整中控台");
        openHubBtn.Click += (_, _) =>
        {
            var id = _targetDeviceId;
            HideFlyout();
            _onOpenHub(id);
        };
        Grid.SetColumn(brand, 0); Grid.SetColumn(openHubBtn, 1);
        header.Children.Add(brand); header.Children.Add(openHubBtn);
        root.Children.Add(header);

        // Device switcher strip
        var devScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _deviceRow,
            Margin = new Thickness(0, 0, 0, 10)
        };
        root.Children.Add(devScroll);

        // Compact Media Card
        var mediaCard = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(13, 11, 13, 11),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var mediaStack = new StackPanel();
        _trackTitle.FontSize = 13.5;
        _trackTitle.FontWeight = FontWeights.SemiBold;
        _trackTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _trackTitle.Text = "等待媒体播放";

        _trackSub.FontSize = 11.5;
        _trackSub.Foreground = HubUiKit.Solid(HubUiKit.InkSecondary);
        _trackSub.TextTrimming = TextTrimming.CharacterEllipsis;
        _trackSub.Margin = new Thickness(0, 2, 0, 10);

        var mediaBtns = new Grid();
        mediaBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mediaBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        mediaBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        mediaBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        mediaBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var prevBtn = MakeCompactTransportBtn("\uE892", "上一首", () => SendMedia("prev"));
        _playGlyph.Text = "\uE768";
        _playGlyph.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        _playGlyph.FontSize = 15;
        _playGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        _playGlyph.VerticalAlignment = VerticalAlignment.Center;
        var playBtn = HubUiKit.CreateExactButton(
            _playGlyph,
            HubUiKit.AccentAmberSoft, Color.FromArgb(72, 233, 152, 83), Color.FromArgb(100, 233, 152, 83), HubUiKit.AccentAmber,
            cornerRadius: 11, padding: new Thickness(0), minHeight: 40, tooltip: "播放或暂停当前媒体");
        playBtn.Click += (_, _) => SendMedia(_isPlaying ? "pause" : "play");
        var nextBtn = MakeCompactTransportBtn("\uE893", "下一首", () => SendMedia("next"));

        Grid.SetColumn(prevBtn, 0); Grid.SetColumn(playBtn, 2); Grid.SetColumn(nextBtn, 4);
        mediaBtns.Children.Add(prevBtn); mediaBtns.Children.Add(playBtn); mediaBtns.Children.Add(nextBtn);

        mediaStack.Children.Add(_trackTitle);
        mediaStack.Children.Add(_trackSub);
        mediaStack.Children.Add(mediaBtns);
        mediaCard.Child = mediaStack;
        root.Children.Add(mediaCard);

        // Master Volume Card
        var volCard = new Border
        {
            Background = HubUiKit.Solid(HubUiKit.BgCard),
            BorderBrush = HubUiKit.Solid(HubUiKit.BorderSubtle),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var volGrid = new Grid();
        volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        volGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        _muteGlyph.Text = "\uE767";
        _muteGlyph.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        _muteGlyph.FontSize = 15;
        _muteGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        var muteBtn = HubUiKit.CreateExactButton(
            _muteGlyph, HubUiKit.BgDeep, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 10, padding: new Thickness(0), minHeight: 38, tooltip: "静音或恢复系统主音量");
        muteBtn.Width = 38;
        muteBtn.Margin = new Thickness(0, 0, 10, 0);
        muteBtn.Click += async (_, _) =>
        {
            var snap = await _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest { Action = "setMasterMute", Muted = !_masterMuted });
            ApplyAudioSnapshot(snap);
        };

        _volPct.Text = "--%";
        _volPct.FontSize = 13;
        _volPct.FontWeight = FontWeights.SemiBold;
        _volPct.Foreground = HubUiKit.Solid(HubUiKit.AccentAmber);
        _volPct.HorizontalAlignment = HorizontalAlignment.Right;
        _volPct.VerticalAlignment = VerticalAlignment.Center;

        _volSlider.ValueChanged += (_, e) =>
        {
            if (_suppressSlider) return;
            _volPct.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
            long now = ProtocolJson.NowMillis();
            if (now - _lastSliderSentMs >= 45)
            {
                _lastSliderSentMs = now;
                _ = _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest { Action = "setMasterVolume", Value = e.NewValue });
            }
        };
        _volSlider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_suppressSlider) return;
            _ = _engine.SendAudioActionAsync(_targetDeviceId, new AudioActionRequest { Action = "setMasterVolume", Value = _volSlider.Value });
        };

        Grid.SetColumn(muteBtn, 0); Grid.SetColumn(_volSlider, 1); Grid.SetColumn(_volPct, 2);
        volGrid.Children.Add(muteBtn); volGrid.Children.Add(_volSlider); volGrid.Children.Add(_volPct);
        volCard.Child = volGrid;
        root.Children.Add(volCard);

        // 2x2 Quick Actions
        _quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        _quickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _quickGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _quickGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        _quickGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _quickGrid.Margin = new Thickness(0, 0, 0, 10);
        RebuildQuickActions();
        root.Children.Add(_quickGrid);

        // Footer
        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var openMainBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "打开声屿主窗口", FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
            HubUiKit.BgCard, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 10, padding: new Thickness(12, 8, 12, 8), minHeight: 38, tooltip: "展开完整海岸主窗口");
        openMainBtn.Click += (_, _) => { HideFlyout(); _onOpenMain(); };

        var exitBtn = HubUiKit.CreateExactButton(
            new TextBlock { Text = "退出", FontSize = 12.5, Foreground = HubUiKit.Solid(Color.FromRgb(255, 198, 198)), HorizontalAlignment = HorizontalAlignment.Center },
            HubUiKit.DangerBg, HubUiKit.DangerBgHover, HubUiKit.DangerBgPressed, Color.FromArgb(72, 240, 106, 106),
            cornerRadius: 10, padding: new Thickness(14, 8, 14, 8), minHeight: 38, tooltip: "彻底退出声屿后台进程");
        exitBtn.Click += (_, _) => { HideFlyout(); _onExit(); };

        Grid.SetColumn(openMainBtn, 0); Grid.SetColumn(exitBtn, 2);
        footer.Children.Add(openMainBtn); footer.Children.Add(exitBtn);
        root.Children.Add(footer);

        shell.Child = root;
        return shell;
    }

    private Button MakeCompactTransportBtn(string glyph, string tip, Action onClick)
    {
        var btn = HubUiKit.CreateExactButton(
            new TextBlock
            {
                Text = glyph,
                FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center
            },
            HubUiKit.BgDeep, HubUiKit.BgCardHover, HubUiKit.BgCardPressed, HubUiKit.BorderSubtle,
            cornerRadius: 11, padding: new Thickness(0), minHeight: 40, tooltip: tip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void RebuildQuickActions()
    {
        _quickGrid.Children.Clear();

        var offBtn = MakeMiniAction("\uE708", "熄灭屏幕", "立即关屏", false, async () =>
        {
            await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "displayOff" });
            _statusLine.Text = "已发送息屏指令";
        });
        var awakeBtn = MakeMiniAction("\uE799", _keepAwake ? "常亮已开" : "防休眠", _keepAwake ? "点击关闭" : "阻止息屏", _keepAwake, async () =>
        {
            var snap = await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "setKeepAwake", Enabled = !_keepAwake });
            _keepAwake = snap.KeepAwake;
            RebuildQuickActions();
            _statusLine.Text = _keepAwake ? "已开启防休眠常亮" : "已关闭防休眠";
        });
        var lockBtn = MakeMiniAction("\uE72E", "锁定屏幕", "立即锁屏", false, async () =>
        {
            await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "lock" });
            _statusLine.Text = "已锁定目标屏幕";
        });
        var wakeBtn = MakeMiniAction("\uE706", "唤醒屏幕", "点亮屏幕", false, async () =>
        {
            await _engine.SendDisplayActionAsync(_targetDeviceId, new DisplayPowerActionRequest { Action = "displayWake" });
            _statusLine.Text = "已唤醒显示器";
        });

        Grid.SetRow(offBtn, 0); Grid.SetColumn(offBtn, 0);
        Grid.SetRow(awakeBtn, 0); Grid.SetColumn(awakeBtn, 2);
        Grid.SetRow(lockBtn, 2); Grid.SetColumn(lockBtn, 0);
        Grid.SetRow(wakeBtn, 2); Grid.SetColumn(wakeBtn, 2);
        _quickGrid.Children.Add(offBtn);
        _quickGrid.Children.Add(awakeBtn);
        _quickGrid.Children.Add(lockBtn);
        _quickGrid.Children.Add(wakeBtn);
    }

    private static Button MakeMiniAction(string glyph, string title, string sub, bool active, Func<Task> onClick)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var ic = new TextBlock
        {
            Text = glyph,
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 15,
            Foreground = HubUiKit.Solid(active ? HubUiKit.AccentAmber : HubUiKit.InkPrimary),
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        txt.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = HubUiKit.Solid(HubUiKit.InkPrimary) });
        txt.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = HubUiKit.Solid(HubUiKit.InkSecondary) });

        Grid.SetColumn(ic, 0); Grid.SetColumn(txt, 1);
        g.Children.Add(ic); g.Children.Add(txt);

        var btn = HubUiKit.CreateExactButton(
            g,
            normalBg: active ? HubUiKit.AccentAmberSoft : HubUiKit.BgCard,
            hoverBg: active ? Color.FromArgb(68, 233, 152, 83) : HubUiKit.BgCardHover,
            pressedBg: HubUiKit.BgCardPressed,
            borderColor: active ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
            cornerRadius: 12, padding: new Thickness(12, 9, 12, 9), minHeight: 50, tooltip: $"{title}：{sub}");
        btn.Click += async (_, _) =>
        {
            try { await onClick(); } catch { }
        };
        return btn;
    }

    private void RefreshDevicesAndMedia()
    {
        _deviceRow.Children.Clear();
        var list = _engine.GetNearbyPeersSnapshot();
        list.Insert(0, _engine.GetLocalDeviceSnapshot());

        if (!list.Any(d => d.DeviceId == _targetDeviceId))
            _targetDeviceId = list[0].DeviceId;

        foreach (var dev in list)
        {
            bool selected = dev.DeviceId == _targetDeviceId;
            var btn = HubUiKit.CreateExactButton(
                new TextBlock
                {
                    Text = dev.DeviceId == _engine.DeviceId ? "本机" : dev.Alias,
                    FontSize = 12,
                    FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = HubUiKit.Solid(selected ? HubUiKit.AccentAmber : HubUiKit.InkSecondary),
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                normalBg: selected ? HubUiKit.AccentAmberSoft : HubUiKit.BgCard,
                hoverBg: HubUiKit.BgCardHover,
                pressedBg: HubUiKit.BgCardPressed,
                borderColor: selected ? HubUiKit.AccentAmber : HubUiKit.BorderSubtle,
                cornerRadius: 10, padding: new Thickness(11, 6, 11, 6), minHeight: 34,
                tooltip: $"切换到 {dev.Alias}");
            btn.Margin = new Thickness(0, 0, 6, 0);
            var id = dev.DeviceId;
            btn.Click += (_, _) =>
            {
                _targetDeviceId = id;
                RefreshDevicesAndMedia();
                _ = LoadLiveControlsAsync();
            };
            _deviceRow.Children.Add(btn);
        }

        var active = list.FirstOrDefault(d => d.DeviceId == _targetDeviceId) ?? list[0];
        var player = active.Sources.FirstOrDefault(s => s.IsPlaying) ?? active.Player;
        _isPlaying = player.IsPlaying;
        _activeSourceId = player.SourceId;
        _trackTitle.Text = string.IsNullOrWhiteSpace(player.Title) ? (player.HasMedia ? player.AppName : "暂无播放中的媒体") : player.Title;
        _trackSub.Text = $"{active.Alias} · {(string.IsNullOrWhiteSpace(player.AppName) ? "系统媒体" : player.AppName)}";
        _playGlyph.Text = _isPlaying ? "\uE769" : "\uE768";
    }

    private void SendMedia(string action)
    {
        _engine.SendCommand(_targetDeviceId, action, 0, _activeSourceId);
        if (action == "pause") _isPlaying = false;
        else if (action == "play") _isPlaying = true;
        _playGlyph.Text = _isPlaying ? "\uE769" : "\uE768";
    }

    private async Task LoadLiveControlsAsync()
    {
        var target = _targetDeviceId;
        _ = _engine.RenewLeaseAsync(target, new[] { "audio", "display" }, 8000);
        var audioTask = _engine.GetAudioSnapshotAsync(target);
        var dispTask = _engine.GetDisplaySnapshotAsync(target);
        await Task.WhenAll(audioTask, dispTask);
        if (!IsVisible || _targetDeviceId != target) return;

        ApplyAudioSnapshot(audioTask.Result);
        _keepAwake = dispTask.Result.KeepAwake;
        RebuildQuickActions();
        UpdateLayout();
        PositionBottomRight();
    }

    private void ApplyAudioSnapshot(AudioSnapshot snap)
    {
        _masterMuted = snap.MasterMuted;
        _muteGlyph.Text = _masterMuted ? "\uE74F" : "\uE767";
        _muteGlyph.Foreground = HubUiKit.Solid(_masterMuted ? HubUiKit.DangerCoral : HubUiKit.InkPrimary);
        _volSlider.IsEnabled = snap.Supported;
        _suppressSlider = true;
        _volSlider.Value = Math.Clamp(snap.MasterVolume, 0, 1);
        _suppressSlider = false;
        _volPct.Text = snap.Supported ? $"{(int)Math.Round(snap.MasterVolume * 100)}%" : "--";
    }
}
