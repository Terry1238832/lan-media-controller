using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LanMediaController.Models;

namespace LanMediaController.UI;

/// <summary>
/// Warm Listening Room Turntable Deck Card with Option 1 In-Card Multi-Source Switcher:
/// - Recessed oat-linen source switcher bar (shown cleanly ONLY when device has >= 2 active sources)
/// - Live spinning vinyl platter + spring-pivoting tonearm (foreground-only 60fps)
/// - Editorial serif Track Title + warm stone Artist subtitle
/// - Warm terracotta Vernier tape scrubber (Control 1)
/// - Tactile physical 3D-keycap Prev / Play-Pause / Next controls (Controls 2, 3, 4 - ZERO emojis)
/// </summary>
internal sealed class PlayerDeckCard
{
    public Border Root { get; }
    private readonly DropShadowEffect _deckShadow;
    private readonly Border _sourceBarBorder;
    private readonly WrapPanel _sourceBarPanel;
    private readonly TurntableVisual _turntable;
    private readonly Ellipse _liveDot;
    private readonly TextBlock _metaLeftText;
    private readonly TextBlock _appLabelText;
    private readonly TextBlock _titleText;
    private readonly TextBlock _artistText;
    private readonly VernierScrubber _scrubber;
    private readonly TextBlock _posText;
    private readonly TextBlock _durText;

    private readonly System.Windows.Controls.Button _toggleBtn;
    private readonly ContentPresenter _toggleIconHost;
    private readonly TextBlock _toggleLabelText;
    private readonly DropShadowEffect _toggleShadow;

    private string _lastDeviceName = "";
    private string _lastPlatform = "windows";
    private string _lastSubTag = "本机";
    private List<PlayerState> _lastSources = new();
    private PlayerState _activePlayer = new();
    private string? _userSelectedSourceId;
    private string _lastSourceBarSignature = "";
    private bool _isPlayingVisual;
    private long _lastDisplayedPosSec = -1;
    private long _lastDisplayedDurSec = -1;

    public PlayerDeckCard(Style oatKeycapStyle, Style heroKeycapStyle, Action<string, double, string> onCommand)
    {
        // Optional In-Card Source Switcher Strip (Visible ONLY when >= 2 active sources exist!)
        _sourceBarPanel = new WrapPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        _sourceBarBorder = new Border
        {
            Background = OpticalTheme.Brush("#EFE9DD"),
            BorderBrush = OpticalTheme.Brush("#E2DACB"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 0, 13),
            Visibility = Visibility.Collapsed,
            Child = _sourceBarPanel
        };

        // Left: Live Spinning Vinyl Platter + Articulated Tonearm
        _turntable = new TurntableVisual { Margin = new Thickness(0, 0, 14, 0) };

        // Right: Quiet Hardware Meta + Editorial Serif Track Hero
        _liveDot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = OpticalTheme.Brush("#C5BDB0"),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _metaLeftText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkSecondaryHex),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var leftMeta = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        leftMeta.Children.Add(_liveDot);
        leftMeta.Children.Add(_metaLeftText);

        _appLabelText = new TextBlock
        {
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };

        var metaGrid = new Grid { Margin = new Thickness(0, 2, 0, 8) };
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(leftMeta, 0);
        Grid.SetColumn(_appLabelText, 1);
        metaGrid.Children.Add(leftMeta);
        metaGrid.Children.Add(_appLabelText);

        _titleText = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Georgia, Songti SC, SimSun, Microsoft YaHei UI"),
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _artistText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex),
            Margin = new Thickness(0, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var infoCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        infoCol.Children.Add(metaGrid);
        infoCol.Children.Add(_titleText);
        infoCol.Children.Add(_artistText);

        var heroGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_turntable, 0);
        Grid.SetColumn(infoCol, 1);
        heroGrid.Children.Add(_turntable);
        heroGrid.Children.Add(infoCol);

        _posText = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkSecondaryHex)
        };
        _durText = new TextBlock
        {
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 11.5,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        // Control 1: Precision Warm Vernier Scrubber
        _scrubber = new VernierScrubber { Margin = new Thickness(0, 0, 0, 3) };
        _scrubber.PreviewValueChanged += val =>
        {
            _lastDisplayedPosSec = -1;
            _posText.Text = ProtocolJson.FormatSeconds(val);
            _posText.Foreground = OpticalTheme.Brush(OpticalTheme.TerracottaHex);
        };
        _scrubber.SeekCommitted += val =>
        {
            _posText.Foreground = OpticalTheme.Brush(_activePlayer.IsPlaying ? OpticalTheme.TerracottaHex : OpticalTheme.InkSecondaryHex);
            onCommand("seek", val, _activePlayer.SourceId);
        };

        var timeGrid = new Grid { Margin = new Thickness(2, 0, 2, 15) };
        timeGrid.Children.Add(_posText);
        timeGrid.Children.Add(_durText);

        // Controls 2, 3, 4: Physical Tactile 3D Keycaps
        var prevContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        prevContent.Children.Add(OpticalTheme.CreateCenteredVectorIcon(OpticalTheme.IconPrev, 12.5, OpticalTheme.InkPrimaryHex));
        prevContent.Children.Add(new TextBlock
        {
            Text = "上一章",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        var prevBtn = new System.Windows.Controls.Button
        {
            Content = prevContent,
            Style = oatKeycapStyle,
            Margin = new Thickness(0, 0, 10, 0)
        };
        prevBtn.Click += (_, _) => onCommand("prev", 0, _activePlayer.SourceId);

        _toggleIconHost = new ContentPresenter
        {
            Content = OpticalTheme.CreateCenteredVectorIcon(OpticalTheme.IconPlay, 13.5, "#FFFDF8"),
            VerticalAlignment = VerticalAlignment.Center
        };
        _toggleLabelText = new TextBlock
        {
            Text = "播放",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush("#FFFDF8"),
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggleStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toggleStack.Children.Add(_toggleIconHost);
        toggleStack.Children.Add(_toggleLabelText);

        _toggleShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#1C1917"),
            BlurRadius = 10,
            ShadowDepth = 2.5,
            Direction = 270,
            Opacity = 0.14
        };
        _toggleBtn = new System.Windows.Controls.Button
        {
            Content = toggleStack,
            Style = heroKeycapStyle,
            Background = OpticalTheme.EspressoActuatorBrush(),
            BorderBrush = OpticalTheme.Brush("#0E0C0B"),
            Effect = _toggleShadow,
            Margin = new Thickness(0, 0, 10, 0)
        };
        _toggleBtn.Click += (_, _) => onCommand(_activePlayer.IsPlaying ? "pause" : "play", 0, _activePlayer.SourceId);

        var nextContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        nextContent.Children.Add(new TextBlock
        {
            Text = "下一章",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        nextContent.Children.Add(OpticalTheme.CreateCenteredVectorIcon(OpticalTheme.IconNext, 12.5, OpticalTheme.InkPrimaryHex));
        var nextBtn = new System.Windows.Controls.Button
        {
            Content = nextContent,
            Style = oatKeycapStyle
        };
        nextBtn.Click += (_, _) => onCommand("next", 0, _activePlayer.SourceId);

        var transportGrid = new Grid();
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.26, GridUnitType.Star) });
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(prevBtn, 0);
        Grid.SetColumn(_toggleBtn, 1);
        Grid.SetColumn(nextBtn, 2);
        transportGrid.Children.Add(prevBtn);
        transportGrid.Children.Add(_toggleBtn);
        transportGrid.Children.Add(nextBtn);

        var body = new StackPanel();
        body.Children.Add(_sourceBarBorder);
        body.Children.Add(heroGrid);
        body.Children.Add(_scrubber);
        body.Children.Add(timeGrid);
        body.Children.Add(transportGrid);

        var innerHighlight = new Border
        {
            CornerRadius = new CornerRadius(21),
            BorderBrush = OpticalTheme.Brush("#FFFFFF"),
            BorderThickness = new Thickness(0, 1.2, 0, 0),
            Padding = new Thickness(19, 18, 19, 19),
            Child = body
        };

        _deckShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#2A2118"),
            BlurRadius = 20,
            ShadowDepth = 4,
            Direction = 270,
            Opacity = 0.06
        };

        Root = new Border
        {
            Background = OpticalTheme.DeckSurfaceBrush(),
            BorderBrush = OpticalTheme.Brush(OpticalTheme.HairlineHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22),
            Margin = new Thickness(0, 0, 0, 15),
            Effect = _deckShadow,
            Child = innerHighlight
        };
    }

    public void Update(string deviceName, string platform, string subTag, PlayerState primaryPlayer, List<PlayerState>? sources, long nowMs, bool snapAnimations)
    {
        _lastDeviceName = deviceName;
        _lastPlatform = platform;
        _lastSubTag = subTag;

        var list = (sources != null && sources.Count > 0)
            ? sources.Select(s => s.Clone()).ToList()
            : new List<PlayerState> { primaryPlayer.Clone() };
        _lastSources = list;

        // Resolve active source: respect user's manual pill pick while that source is still present
        PlayerState chosen;
        if (!string.IsNullOrEmpty(_userSelectedSourceId))
        {
            var matched = list.FirstOrDefault(s => string.Equals(s.SourceId, _userSelectedSourceId, StringComparison.OrdinalIgnoreCase));
            if (matched != null)
            {
                chosen = matched;
            }
            else
            {
                _userSelectedSourceId = null;
                chosen = list.FirstOrDefault(s => s.IsPlaying) ?? primaryPlayer.Clone();
            }
        }
        else
        {
            chosen = list.FirstOrDefault(s => s.IsPlaying) ?? list[0];
        }

        RebuildSourceBarIfNeeded(list, chosen.SourceId, nowMs);
        ApplyActivePlayerVisual(chosen, nowMs, snapAnimations);
    }

    private void RebuildSourceBarIfNeeded(List<PlayerState> sources, string activeSourceId, long nowMs)
    {
        if (sources.Count < 2)
        {
            _sourceBarBorder.Visibility = Visibility.Collapsed;
            _lastSourceBarSignature = "";
            return;
        }

        _sourceBarBorder.Visibility = Visibility.Visible;
        var sig = string.Join("||", sources.Select(s => $"{s.SourceId}|{s.AppName}|{s.IsPlaying}|{string.Equals(s.SourceId, activeSourceId, StringComparison.OrdinalIgnoreCase)}"));
        if (sig == _lastSourceBarSignature) return;
        _lastSourceBarSignature = sig;

        _sourceBarPanel.Children.Clear();
        foreach (var src in sources)
        {
            var srcId = src.SourceId;
            bool selected = string.Equals(srcId, activeSourceId, StringComparison.OrdinalIgnoreCase);
            var label = string.IsNullOrWhiteSpace(src.AppName) ? "音源" : src.AppName;

            var dot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = OpticalTheme.Brush(src.IsPlaying ? OpticalTheme.TerracottaHex : "#B8B0A3"),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var text = new TextBlock
            {
                Text = label,
                FontSize = 11.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = OpticalTheme.Brush(selected ? OpticalTheme.InkPrimaryHex : OpticalTheme.InkSecondaryHex),
                VerticalAlignment = VerticalAlignment.Center
            };
            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            row.Children.Add(dot);
            row.Children.Add(text);

            var pill = new Border
            {
                Background = selected ? OpticalTheme.Brush("#FFFDF8") : System.Windows.Media.Brushes.Transparent,
                BorderBrush = selected ? OpticalTheme.Brush(src.IsPlaying ? "#DF9E82" : "#DDD4C4") : System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8.5),
                Padding = new Thickness(10, 4.5, 10, 4.5),
                Margin = new Thickness(1.5),
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = row
            };
            if (selected)
            {
                pill.Effect = new DropShadowEffect
                {
                    Color = OpticalTheme.ColorFromHex("#2A2118"),
                    BlurRadius = 5,
                    ShadowDepth = 1,
                    Direction = 270,
                    Opacity = 0.07
                };
            }

            pill.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _userSelectedSourceId = srcId;
                var picked = _lastSources.FirstOrDefault(s => string.Equals(s.SourceId, srcId, StringComparison.OrdinalIgnoreCase));
                if (picked != null)
                {
                    RebuildSourceBarIfNeeded(_lastSources, picked.SourceId, ProtocolJson.NowMillis());
                    ApplyActivePlayerVisual(picked, ProtocolJson.NowMillis(), snapAnimations: false);
                }
            };

            _sourceBarPanel.Children.Add(pill);
        }
    }

    private void ApplyActivePlayerVisual(PlayerState player, long nowMs, bool snapAnimations)
    {
        _activePlayer = player.Clone();
        _isPlayingVisual = player.IsPlaying;

        string platformLabel = ProtocolJson.PlatformDisplayName(_lastPlatform).ToUpperInvariant();
        _metaLeftText.Text = $"{_lastDeviceName} · {platformLabel} · {_lastSubTag}";
        _liveDot.Fill = OpticalTheme.Brush(player.IsPlaying ? OpticalTheme.TerracottaHex : (_lastSubTag == "本机" ? "#A39B8F" : OpticalTheme.SageHex));

        _appLabelText.Text = string.IsNullOrWhiteSpace(player.AppName) ? "" : player.AppName;
        _appLabelText.Foreground = OpticalTheme.Brush(player.IsPlaying ? OpticalTheme.TerracottaHex : OpticalTheme.InkMutedHex);

        if (!player.HasMedia && string.IsNullOrWhiteSpace(player.Title) && string.IsNullOrWhiteSpace(player.AppName))
        {
            _titleText.Text = "等待唱片落针";
            _titleText.Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex);
            _artistText.Text = "在任意设备上播放音乐或有声书即可同步";
        }
        else
        {
            _titleText.Text = !string.IsNullOrWhiteSpace(player.Title)
                ? player.Title
                : (player.IsPlaying ? "正在播放" : "已暂停");
            _titleText.Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex);
            _artistText.Text = !string.IsNullOrWhiteSpace(player.Artist)
                ? player.Artist
                : (!string.IsNullOrWhiteSpace(player.AppName) ? player.AppName : (player.IsPlaying ? "正在播放" : "已暂停"));
        }

        _turntable.SetPlaying(player.IsPlaying, snapAnimations);

        _toggleIconHost.Content = OpticalTheme.CreateCenteredVectorIcon(
            player.IsPlaying ? OpticalTheme.IconPause : OpticalTheme.IconPlay,
            13.5,
            "#FFFDF8");
        _toggleLabelText.Text = player.IsPlaying ? "暂停" : "播放";
        _toggleBtn.Background = player.IsPlaying ? OpticalTheme.TerracottaActuatorBrush() : OpticalTheme.EspressoActuatorBrush();
        _toggleBtn.BorderBrush = OpticalTheme.Brush(player.IsPlaying ? "#A6401D" : "#0E0C0B");
        _toggleShadow.Color = OpticalTheme.ColorFromHex(player.IsPlaying ? OpticalTheme.TerracottaHex : "#1C1917");
        _toggleShadow.Opacity = player.IsPlaying ? 0.28 : 0.14;

        Root.BorderBrush = OpticalTheme.Brush(player.IsPlaying ? OpticalTheme.ActiveHairlineHex : OpticalTheme.HairlineHex);
        _deckShadow.Color = OpticalTheme.ColorFromHex(player.IsPlaying ? "#B8532E" : "#2A2118");
        _deckShadow.Opacity = player.IsPlaying ? 0.10 : 0.06;
        _deckShadow.BlurRadius = player.IsPlaying ? 24 : 18;

        TickTimeline(nowMs, snapAnimations);
    }

    public void TickTimeline(long nowMs, bool snapImmediately)
    {
        if (_scrubber.IsDragging) return;
        var maxDur = Math.Max(1.0, _activePlayer.Duration > 0 ? _activePlayer.Duration : 300.0);
        var pos = Math.Min(maxDur, _activePlayer.LivePosition(nowMs));
        _scrubber.SetTargetState(pos, maxDur, _activePlayer.IsPlaying, snapImmediately);
        var posSec = (long)Math.Floor(Math.Max(0, pos));
        if (posSec != _lastDisplayedPosSec)
        {
            _lastDisplayedPosSec = posSec;
            _posText.Text = ProtocolJson.FormatSeconds(pos);
        }
        _posText.Foreground = OpticalTheme.Brush(_activePlayer.IsPlaying ? OpticalTheme.TerracottaHex : OpticalTheme.InkSecondaryHex);
        var durSec = _activePlayer.Duration > 0 ? (long)Math.Floor(_activePlayer.Duration) : -2L;
        if (durSec != _lastDisplayedDurSec)
        {
            _lastDisplayedDurSec = durSec;
            _durText.Text = _activePlayer.Duration > 0 ? ProtocolJson.FormatSeconds(_activePlayer.Duration) : "--:--";
        }
    }

    public void StepForegroundFrame(double timeSec, double dt)
    {
        if (_activePlayer.IsPlaying && !_scrubber.IsDragging)
        {
            var maxDur = Math.Max(1.0, _activePlayer.Duration > 0 ? _activePlayer.Duration : 300.0);
            var pos = Math.Min(maxDur, _activePlayer.LivePosition(ProtocolJson.NowMillis()));
            _scrubber.SetTargetState(pos, maxDur, true, false);
            var posSec = (long)Math.Floor(Math.Max(0, pos));
            if (posSec != _lastDisplayedPosSec)
            {
                _lastDisplayedPosSec = posSec;
                _posText.Text = ProtocolJson.FormatSeconds(pos);
            }
        }
        _turntable.StepFrame(timeSec, dt);
        _scrubber.StepFrame(timeSec, dt);

        if (_isPlayingVisual)
        {
            double breath = 0.5 + 0.5 * Math.Sin(timeSec * (2.0 * Math.PI / 5.0));
            _deckShadow.Opacity = 0.085 + breath * 0.04;
            _toggleShadow.Opacity = 0.24 + breath * 0.10;
        }
    }
}
