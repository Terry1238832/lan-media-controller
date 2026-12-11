using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using LanMediaController.Models;

namespace LanMediaController.UI;

/// <summary>
/// Sculpted Architectural Audio Deck Card:
/// - Machined porcelain surface with 1px inner top highlight bevel + dual-layer shadow
/// - Quiet Swiss metadata header (NO noisy colored badge soup)
/// - Large split Track Title + Artist stage + foreground-only 4-bar acoustic wave
/// - Precision damped Vernier Scrubber (Control 1)
/// - Sculpted vector transport dock: Prev / Play-Pause / Next (Controls 2, 3, 4 - ZERO emojis)
/// </summary>
internal sealed class PlayerDeckCard
{
    public Border Root { get; }
    private readonly DropShadowEffect _deckShadow;
    private readonly Ellipse _liveDot;
    private readonly TextBlock _metaLeftText;
    private readonly TextBlock _appLabelText;
    private readonly TextBlock _titleText;
    private readonly TextBlock _artistText;
    private readonly AcousticWaveVisual _waveVisual;
    private readonly VernierScrubber _scrubber;
    private readonly TextBlock _posText;
    private readonly TextBlock _durText;

    private readonly System.Windows.Controls.Button _toggleBtn;
    private readonly ContentPresenter _toggleIconHost;
    private readonly TextBlock _toggleLabelText;
    private readonly DropShadowEffect _toggleShadow;

    private PlayerState _lastPlayer = new();
    private bool _isPlayingVisual;

    public PlayerDeckCard(Style tactileSecondaryStyle, Style heroActuatorStyle, Action<string, double> onCommand)
    {
        // Row 1: Quiet Swiss Hardware Meta Line (no boxed badges!)
        _liveDot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = OpticalTheme.Brush("#C7CDD8"),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        _metaLeftText = new TextBlock
        {
            FontSize = 11,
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
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        var metaGrid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(leftMeta, 0);
        Grid.SetColumn(_appLabelText, 1);
        metaGrid.Children.Add(leftMeta);
        metaGrid.Children.Add(_appLabelText);

        // Row 2: Hero Track Title + Artist + Live Acoustic Resonance Wave
        _titleText = new TextBlock
        {
            FontSize = 18.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _artistText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex),
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var trackCol = new StackPanel();
        trackCol.Children.Add(_titleText);
        trackCol.Children.Add(_artistText);

        _waveVisual = new AcousticWaveVisual { Margin = new Thickness(12, 0, 0, 0) };

        var heroGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(trackCol, 0);
        Grid.SetColumn(_waveVisual, 1);
        heroGrid.Children.Add(trackCol);
        heroGrid.Children.Add(_waveVisual);

        // Control 1: Precision Damped Vernier Caliper Scrubber
        _scrubber = new VernierScrubber { Margin = new Thickness(0, 0, 0, 4) };
        _scrubber.PreviewValueChanged += val =>
        {
            _posText.Text = ProtocolJson.FormatSeconds(val);
            _posText.Foreground = OpticalTheme.Brush(OpticalTheme.CobaltHex);
        };
        _scrubber.SeekCommitted += val =>
        {
            _posText.Foreground = OpticalTheme.Brush(_lastPlayer.IsPlaying ? OpticalTheme.CobaltHex : OpticalTheme.InkSecondaryHex);
            onCommand("seek", val);
        };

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
        var timeGrid = new Grid { Margin = new Thickness(2, 0, 2, 16) };
        timeGrid.Children.Add(_posText);
        timeGrid.Children.Add(_durText);

        // Controls 2, 3, 4: Sculpted Tactile Transport Cluster (Custom Vector Paths, ZERO emojis!)
        var prevContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        prevContent.Children.Add(OpticalTheme.CreateVectorIcon(OpticalTheme.IconPrev, 11.5, OpticalTheme.InkPrimaryHex));
        prevContent.Children.Add(new TextBlock
        {
            Text = "上一章",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        var prevBtn = new System.Windows.Controls.Button
        {
            Content = prevContent,
            Style = tactileSecondaryStyle,
            Margin = new Thickness(0, 0, 10, 0)
        };
        prevBtn.Click += (_, _) => onCommand("prev", 0);

        _toggleIconHost = new ContentPresenter
        {
            Content = OpticalTheme.CreateVectorIcon(OpticalTheme.IconPlay, 12.5, "#FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center
        };
        _toggleLabelText = new TextBlock
        {
            Text = "播放",
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush("#FFFFFF"),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var toggleStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toggleStack.Children.Add(_toggleIconHost);
        toggleStack.Children.Add(_toggleLabelText);

        _toggleShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#0F172A"),
            BlurRadius = 12,
            ShadowDepth = 3,
            Direction = 270,
            Opacity = 0.14
        };
        _toggleBtn = new System.Windows.Controls.Button
        {
            Content = toggleStack,
            Style = heroActuatorStyle,
            Background = OpticalTheme.ObsidianActuatorBrush(),
            Effect = _toggleShadow,
            Margin = new Thickness(0, 0, 10, 0)
        };
        _toggleBtn.Click += (_, _) => onCommand("toggle", 0);

        var nextContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        nextContent.Children.Add(new TextBlock
        {
            Text = "下一章",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = OpticalTheme.Brush(OpticalTheme.InkPrimaryHex),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        nextContent.Children.Add(OpticalTheme.CreateVectorIcon(OpticalTheme.IconNext, 11.5, OpticalTheme.InkPrimaryHex));
        var nextBtn = new System.Windows.Controls.Button
        {
            Content = nextContent,
            Style = tactileSecondaryStyle
        };
        nextBtn.Click += (_, _) => onCommand("next", 0);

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
        body.Children.Add(metaGrid);
        body.Children.Add(heroGrid);
        body.Children.Add(_scrubber);
        body.Children.Add(timeGrid);
        body.Children.Add(transportGrid);

        // Inner top-edge machined white highlight bevel for genuine tactile depth
        var innerBevel = new Border
        {
            CornerRadius = new CornerRadius(21),
            BorderBrush = OpticalTheme.Brush("#FFFFFF"),
            BorderThickness = new Thickness(0, 1.2, 0, 0),
            Padding = new Thickness(20, 18, 20, 20),
            Child = body
        };

        _deckShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#0F172A"),
            BlurRadius = 22,
            ShadowDepth = 5,
            Direction = 270,
            Opacity = 0.055
        };

        Root = new Border
        {
            Background = OpticalTheme.DeckSurfaceBrush(),
            BorderBrush = OpticalTheme.Brush(OpticalTheme.HairlineHex),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22),
            Margin = new Thickness(0, 0, 0, 14),
            Effect = _deckShadow,
            Child = innerBevel
        };
    }

    public void Update(string deviceName, string platform, string subTag, PlayerState player, long nowMs, bool snapAnimations)
    {
        _lastPlayer = player.Clone();
        _isPlayingVisual = player.IsPlaying;

        string platformLabel = ProtocolJson.PlatformDisplayName(platform).ToUpperInvariant();
        _metaLeftText.Text = $"{deviceName}  ·  {platformLabel}  ·  {subTag}";
        _liveDot.Fill = OpticalTheme.Brush(player.IsPlaying ? OpticalTheme.CobaltHex : (subTag == "本机" ? "#9AA4B2" : "#64A8FF"));

        _appLabelText.Text = string.IsNullOrWhiteSpace(player.AppName) ? "" : player.AppName;
        _appLabelText.Foreground = OpticalTheme.Brush(player.IsPlaying ? "#1464E2" : OpticalTheme.InkMutedHex);

        // Split Title & Artist cleanly for authentic audio-deck typography
        if (!player.HasMedia && string.IsNullOrWhiteSpace(player.Title) && string.IsNullOrWhiteSpace(player.AppName))
        {
            _titleText.Text = "等待媒体播放";
            _titleText.Foreground = OpticalTheme.Brush(OpticalTheme.InkMutedHex);
            _artistText.Text = "播放音乐或有声书后自动同步";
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

        _waveVisual.SetPlaying(player.IsPlaying, snapAnimations);

        _toggleIconHost.Content = OpticalTheme.CreateVectorIcon(
            player.IsPlaying ? OpticalTheme.IconPause : OpticalTheme.IconPlay,
            12.5,
            "#FFFFFF");
        _toggleLabelText.Text = player.IsPlaying ? "暂停" : "播放";
        _toggleBtn.Background = player.IsPlaying ? OpticalTheme.CobaltActuatorBrush() : OpticalTheme.ObsidianActuatorBrush();
        _toggleShadow.Color = OpticalTheme.ColorFromHex(player.IsPlaying ? OpticalTheme.CobaltHex : "#0F172A");
        _toggleShadow.Opacity = player.IsPlaying ? 0.28 : 0.14;

        Root.BorderBrush = OpticalTheme.Brush(player.IsPlaying ? OpticalTheme.ActiveHairlineHex : OpticalTheme.HairlineHex);
        _deckShadow.Color = OpticalTheme.ColorFromHex(player.IsPlaying ? OpticalTheme.CobaltHex : "#0F172A");
        _deckShadow.Opacity = player.IsPlaying ? 0.10 : 0.055;
        _deckShadow.BlurRadius = player.IsPlaying ? 26 : 20;

        TickTimeline(nowMs, snapAnimations);
    }

    public void TickTimeline(long nowMs, bool snapImmediately)
    {
        if (_scrubber.IsDragging) return;
        var maxDur = Math.Max(1.0, _lastPlayer.Duration > 0 ? _lastPlayer.Duration : 300.0);
        var pos = Math.Min(maxDur, _lastPlayer.LivePosition(nowMs));
        _scrubber.SetTargetState(pos, maxDur, _lastPlayer.IsPlaying, snapImmediately);
        _posText.Text = ProtocolJson.FormatSeconds(pos);
        _posText.Foreground = OpticalTheme.Brush(_lastPlayer.IsPlaying ? OpticalTheme.CobaltHex : OpticalTheme.InkSecondaryHex);
        _durText.Text = _lastPlayer.Duration > 0 ? ProtocolJson.FormatSeconds(_lastPlayer.Duration) : "--:--";
    }

    /// <summary>Called ONLY in ForegroundActive tier at 60fps.</summary>
    public void StepForegroundFrame(double timeSec, double dt)
    {
        _scrubber.StepFrame(timeSec, dt);
        _waveVisual.StepFrame(timeSec, dt);

        // Seamless 5-second optical breathing aura while playing in foreground
        if (_isPlayingVisual)
        {
            double breath = 0.5 + 0.5 * Math.Sin(timeSec * (2.0 * Math.PI / 5.0));
            _deckShadow.Opacity = 0.085 + breath * 0.045;
            _toggleShadow.Opacity = 0.24 + breath * 0.12;
        }
    }
}
