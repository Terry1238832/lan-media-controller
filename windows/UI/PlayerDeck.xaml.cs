using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using LanMediaController.Models;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace LanMediaController.UI;

public partial class PlayerDeck : System.Windows.Controls.UserControl
{
    private readonly Dictionary<string, string> _preferences = new();
    private DeviceRecord _device = new();
    private PlayerState _player = new();
    private bool _settingPosition;
    private bool _seeking;
    private long _shownSecond = -1;
    public event Action<string, double, string>? Command;
    public event Action? MotionChanged;
    public bool NeedsAnimation => Turntable.NeedsAnimation;

    public PlayerDeck() => InitializeComponent();

    internal void UpdatePlayer(DeviceRecord device, bool snap)
    {
        _preferences.TryGetValue(device.DeviceId, out var preferred);
        var next = device.Sources.FirstOrDefault(s => preferred != null && SameSource(s.SourceId, preferred));
        if (next == null)
        {
            _preferences.Remove(device.DeviceId);
            next = device.Sources.FirstOrDefault(s => s.IsPlaying)
                ?? device.Sources.FirstOrDefault(s => SameSource(s.SourceId, device.Player.SourceId))
                ?? device.Sources.FirstOrDefault() ?? device.Player;
        }

        if (_device.DeviceId != device.DeviceId || !SameSource(_player.SourceId, next.SourceId)
            || _player.Title != next.Title || next.Duration <= 0)
            CancelSeek();
        _device = device;
        _player = next;

        bool available = next.HasMedia || next.IsPlaying || next.Duration > 0 || !string.IsNullOrWhiteSpace(next.Title);
        bool multiple = device.Sources.Count > 1;
        AppLabel.Text = string.IsNullOrWhiteSpace(next.AppName) ? "选择音源" : next.AppName;
        SourceButton.Visibility = multiple || !string.IsNullOrWhiteSpace(next.AppName) ? Visibility.Visible : Visibility.Hidden;
        SourceButton.IsHitTestVisible = SourceButton.Focusable = multiple;
        SourceButton.Cursor = multiple ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
        Caret.Visibility = multiple ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = !available ? "等待播放" : next.IsPlaying ? "正在播放" : "已暂停";
        TrackTitle.Text = !available ? "暂无播放内容" : !string.IsNullOrWhiteSpace(next.Title) ? next.Title : !string.IsNullOrWhiteSpace(next.AppName) ? next.AppName : Status.Text;
        Artist.Text = !available ? "在所选设备上播放音乐或有声书，即可在这里控制"
            : !string.IsNullOrWhiteSpace(next.Artist) ? next.Artist : device.Alias;
        PlayGlyph.Visibility = next.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
        PauseGlyph.Visibility = next.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        Play.ToolTip = next.IsPlaying ? "暂停" : "播放";
        AutomationProperties.SetName(Play, (string)Play.ToolTip);
        Previous.IsEnabled = Next.IsEnabled = Play.IsEnabled = available;
        Timeline.IsEnabled = Forward.IsEnabled = Back.IsEnabled = next.Duration > 0;
        DurationLabel.Text = next.Duration > 0 ? ProtocolJson.FormatSeconds(next.Duration) : "--:--";
        Turntable.SetPlaying(next.IsPlaying, snap);
        Tick(ProtocolJson.NowMillis());
    }

    private static bool SameSource(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void ChooseSource(object sender, RoutedEventArgs e)
    {
        if (_device.Sources.Count < 2) return;
        var target = _device.DeviceId;
        var menu = new ContextMenu { PlacementTarget = SourceButton, Placement = PlacementMode.Bottom };
        foreach (var source in _device.Sources)
        {
            var item = new MenuItem
            {
                Header = string.IsNullOrWhiteSpace(source.AppName) ? source.Title : source.AppName,
                IsChecked = SameSource(_player.SourceId, source.SourceId),
                ToolTip = source.DisplayTrackLine()
            };
            item.Click += (_, _) =>
            {
                if (target == _device.DeviceId) SelectSource(source.SourceId);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal void SelectSource(string id)
    {
        if (!_device.Sources.Any(s => SameSource(s.SourceId, id))) return;
        _preferences[_device.DeviceId] = id;
        UpdatePlayer(_device, false);
        MotionChanged?.Invoke();
    }

    public void Tick(long now)
    {
        if (_seeking) return;
        double position = _player.LivePosition(now);
        _settingPosition = true;
        Timeline.Maximum = _player.Duration > 0 ? _player.Duration : 1;
        Timeline.Value = _player.Duration > 0 ? position : 0;
        _settingPosition = false;
        ShowPosition(position);
    }

    private void ShowPosition(double seconds)
    {
        var whole = (long)seconds;
        if (_shownSecond != whole)
        {
            _shownSecond = whole;
            PositionLabel.Text = ProtocolJson.FormatSeconds(seconds);
        }
        Turntable.SetProgress(_player.Duration > 0 ? seconds / _player.Duration : 0);
    }

    public void StepFrame(double dt) => Turntable.StepFrame(dt);

    private void TogglePlayback(object sender, RoutedEventArgs e) => Command?.Invoke(_player.IsPlaying ? "pause" : "play", 0, _player.SourceId);
    private void SkipPrevious(object sender, RoutedEventArgs e) => Command?.Invoke("prev", 0, _player.SourceId);
    private void SkipNext(object sender, RoutedEventArgs e) => Command?.Invoke("next", 0, _player.SourceId);
    private void SkipBack(object sender, RoutedEventArgs e) => Seek(_player.LivePosition(ProtocolJson.NowMillis()) - 15);
    private void SkipForward(object sender, RoutedEventArgs e) => Seek(_player.LivePosition(ProtocolJson.NowMillis()) + 15);

    private void Seek(double value)
    {
        if (_player.Duration > 0)
            Command?.Invoke("seek", Math.Clamp(value, 0, _player.Duration), _player.SourceId);
    }

    private void OnSeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingPosition) return;
        ShowPosition(e.NewValue);
        if (!_seeking) Seek(e.NewValue); // keyboard or assistive technology
    }

    private void BeginSeek(object sender, MouseButtonEventArgs e)
    {
        Timeline.Focus();
        _seeking = Timeline.CaptureMouse();
        if (_seeking) MoveSeek(sender, e);
        e.Handled = true;
    }

    private void MoveSeek(object sender, MouseEventArgs e)
    {
        if (!_seeking) return;
        var ratio = (e.GetPosition(Timeline).X - 7) / Math.Max(1, Timeline.ActualWidth - 14);
        Timeline.Value = Math.Clamp(ratio, 0, 1) * Timeline.Maximum;
        e.Handled = true;
    }

    private void EndSeek(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        MoveSeek(sender, e);
        var value = Timeline.Value;
        _seeking = false;
        Timeline.ReleaseMouseCapture();
        Seek(value);
    }

    private void SeekCaptureLost(object sender, MouseEventArgs e) => CancelSeek();

    public void CancelSeek()
    {
        if (!_seeking) return;
        _seeking = false;
        Timeline.ReleaseMouseCapture();
        Tick(ProtocolJson.NowMillis());
    }
}
