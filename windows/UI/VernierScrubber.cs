using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LanMediaController.UI;

/// <summary>
/// Machined Vernier Caliper audio scrubber:
/// - 45 rhythmic precision ticks (every 5th elongated & crisper, cosine fade at both ends)
/// - Recessed hardware channel + cobalt active track
/// - 60fps exponentially damped liquid-glass lens thumb (smooth physical weight, never jumps)
/// - Only animates in foreground via StepFrame(timeSec, dt); snaps cleanly when inactive.
/// </summary>
internal sealed class VernierScrubber : Grid
{
    private const int TickCount = 45;
    private readonly Canvas _canvas = new() { Height = 34, Background = System.Windows.Media.Brushes.Transparent };
    private readonly Border _channelWell;
    private readonly Border _trackFill;
    private readonly List<System.Windows.Shapes.Rectangle> _ticks = new(TickCount);
    private readonly Border _thumb;
    private readonly DropShadowEffect _thumbShadow;
    private readonly Ellipse _thumbSpecHighlight;

    private double _maximum = 300.0;
    private double _targetValue = 0.0;
    private double _visualRatio = 0.0;
    private double _visualThumbScale = 1.0;
    private bool _hasInitializedRatio;
    private bool _isPlaying;
    private bool _isDragging;
    private bool _isHovering;

    private readonly SolidColorBrush _activeMajorBrush = OpticalTheme.Brush("#1677FF");
    private readonly SolidColorBrush _activeMinorBrush = OpticalTheme.Brush("#82C0FF");
    private readonly SolidColorBrush _idleMajorBrush = OpticalTheme.Brush("#B3BCCB");
    private readonly SolidColorBrush _idleMinorBrush = OpticalTheme.Brush("#D7DCE5");

    public event Action<double>? PreviewValueChanged;
    public event Action<double>? SeekCommitted;

    public bool IsDragging => _isDragging;

    public VernierScrubber()
    {
        Height = 34;
        Cursor = System.Windows.Input.Cursors.Hand;
        ClipToBounds = false;

        // Subtle recessed machined channel
        _channelWell = new Border
        {
            Height = 3.5,
            CornerRadius = new CornerRadius(1.75),
            Background = OpticalTheme.Brush("#E6E9F0"),
            BorderBrush = OpticalTheme.Brush("#DCE0E8"),
            BorderThickness = new Thickness(0, 0.7, 0, 0),
            IsHitTestVisible = false
        };

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 0)
        };
        fillBrush.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#53AEFF"), 0.0));
        fillBrush.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#1677FF"), 0.7));
        fillBrush.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#0C55D8"), 1.0));

        _trackFill = new Border
        {
            Height = 3.5,
            CornerRadius = new CornerRadius(1.75),
            Background = fillBrush,
            IsHitTestVisible = false
        };

        _canvas.Children.Add(_channelWell);
        _canvas.Children.Add(_trackFill);

        for (int i = 0; i < TickCount; i++)
        {
            bool major = (i % 5 == 0);
            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = major ? 1.5 : 1.0,
                Height = major ? 13.0 : 6.0,
                RadiusX = 0.75,
                RadiusY = 0.75,
                IsHitTestVisible = false
            };
            _ticks.Add(rect);
            _canvas.Children.Add(rect);
        }

        // Optical Refractive Liquid-Glass Lens Thumb
        var lensBg = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        lensBg.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#FFFFFF"), 0.0));
        lensBg.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#F5FAFF"), 0.55));
        lensBg.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#DCEEFF"), 1.0));

        _thumbShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#1677FF"),
            BlurRadius = 10,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.24
        };

        var lensGrid = new Grid();
        _thumbSpecHighlight = new Ellipse
        {
            Width = 7,
            Height = 4,
            Fill = OpticalTheme.Brush("#FFFFFF"),
            Opacity = 0.9,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2.5, 2, 0, 0)
        };
        var coreDot = new Ellipse
        {
            Width = 5.5,
            Height = 5.5,
            Fill = OpticalTheme.Brush("#1677FF"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        lensGrid.Children.Add(_thumbSpecHighlight);
        lensGrid.Children.Add(coreDot);

        _thumb = new Border
        {
            Width = 19,
            Height = 19,
            CornerRadius = new CornerRadius(9.5),
            Background = lensBg,
            BorderBrush = OpticalTheme.Brush("#64B5FF"),
            BorderThickness = new Thickness(1.4),
            Effect = _thumbShadow,
            Child = lensGrid,
            IsHitTestVisible = false
        };
        _canvas.Children.Add(_thumb);
        Children.Add(_canvas);

        SizeChanged += (_, _) => Redraw(0);
        MouseEnter += (_, _) => { _isHovering = true; Redraw(0); };
        MouseLeave += (_, _) => { _isHovering = false; Redraw(0); };
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) =>
        {
            if (_isDragging)
            {
                _isDragging = false;
                SeekCommitted?.Invoke(_targetValue);
            }
        };
    }

    public void SetTargetState(double value, double maximum, bool isPlaying, bool snapImmediately)
    {
        _maximum = Math.Max(1.0, maximum);
        _isPlaying = isPlaying;
        if (!_isDragging)
        {
            _targetValue = Math.Clamp(value, 0.0, _maximum);
            double targetRatio = _targetValue / _maximum;
            if (!_hasInitializedRatio || snapImmediately)
            {
                _visualRatio = targetRatio;
                _hasInitializedRatio = true;
                Redraw(0);
            }
        }
    }

    public void StepFrame(double timeSec, double dt)
    {
        double targetRatio = Math.Clamp(_targetValue / _maximum, 0.0, 1.0);
        // Exponential damping: crisp response while dragging, silky weighted inertia otherwise
        double speed = _isDragging ? 28.0 : 12.0;
        double alpha = 1.0 - Math.Exp(-speed * dt);
        _visualRatio += (targetRatio - _visualRatio) * alpha;

        double targetScale = _isDragging ? 1.18 : (_isHovering ? 1.07 : 1.0);
        _visualThumbScale += (targetScale - _visualThumbScale) * (1.0 - Math.Exp(-18.0 * dt));

        Redraw(timeSec);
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
        SeekCommitted?.Invoke(_targetValue);
        e.Handled = true;
    }

    private void UpdateFromPointer(double x)
    {
        double pad = 10.0;
        double usable = Math.Max(1.0, _canvas.ActualWidth - pad * 2.0);
        double ratio = Math.Clamp((x - pad) / usable, 0.0, 1.0);
        _targetValue = ratio * _maximum;
        PreviewValueChanged?.Invoke(_targetValue);
        Redraw(0);
    }

    private void Redraw(double timeSec)
    {
        double w = _canvas.ActualWidth;
        if (w <= 24) return;

        double pad = 10.0;
        double usable = Math.Max(1.0, w - pad * 2.0);
        double ratio = Math.Clamp(_visualRatio, 0.0, 1.0);
        double thumbX = pad + ratio * usable;
        double trackY = 21.0;

        _channelWell.Width = usable;
        Canvas.SetLeft(_channelWell, pad);
        Canvas.SetTop(_channelWell, trackY);

        _trackFill.Width = Math.Max(0.0, ratio * usable);
        Canvas.SetLeft(_trackFill, pad);
        Canvas.SetTop(_trackFill, trackY);

        for (int i = 0; i < TickCount; i++)
        {
            double frac = (double)i / (TickCount - 1);
            double tx = pad + frac * usable;
            bool major = (i % 5 == 0);
            bool passed = frac <= ratio + 0.004;

            // Smooth cosine fade-out on outer 18% edges (Dinggao rhythmic rule)
            double edgeDist = Math.Min(frac, 1.0 - frac);
            double tEdge = Math.Clamp(edgeDist / 0.18, 0.0, 1.0);
            double edgeAlpha = 0.16 + 0.84 * (0.5 - 0.5 * Math.Cos(tEdge * Math.PI));

            // Subtle optical magnification boost for ticks right beside the glass lens
            double distToLens = Math.Abs(frac - ratio);
            double nearLens = Math.Max(0.0, 1.0 - distToLens / 0.075);

            var rect = _ticks[i];
            double baseH = major ? 12.5 : 6.0;
            double h = baseH + nearLens * 2.5;
            rect.Height = h;
            rect.Fill = passed ? (major ? _activeMajorBrush : _activeMinorBrush) : (major ? _idleMajorBrush : _idleMinorBrush);
            rect.Opacity = Math.Min(1.0, edgeAlpha + nearLens * 0.25);

            Canvas.SetLeft(rect, tx - rect.Width * 0.5);
            Canvas.SetTop(rect, (major ? 2.5 : 7.5) - nearLens * 1.2);
        }

        double thumbSize = 19.0 * _visualThumbScale;
        _thumb.Width = thumbSize;
        _thumb.Height = thumbSize;
        _thumb.CornerRadius = new CornerRadius(thumbSize * 0.5);
        _thumb.BorderBrush = OpticalTheme.Brush(_isPlaying || _isDragging ? "#1677FF" : "#8CC4FF");

        // Gentle 5-second optical breathing on lens caustic when playing in foreground
        double breath = (_isPlaying && timeSec > 0) ? (0.5 + 0.5 * Math.Sin(timeSec * (2.0 * Math.PI / 5.0))) : 0.0;
        _thumbShadow.Opacity = _isDragging ? 0.42 : (_isPlaying ? (0.26 + breath * 0.14) : 0.14);
        _thumbShadow.BlurRadius = _isDragging ? 14 : (9 + breath * 4);

        Canvas.SetLeft(_thumb, thumbX - thumbSize * 0.5);
        Canvas.SetTop(_thumb, trackY + 1.75 - thumbSize * 0.5);
    }
}
