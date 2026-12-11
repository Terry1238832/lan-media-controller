using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LanMediaController.UI;

/// <summary>
/// Live Tactile Vinyl Turntable Platter + Articulated Tonearm:
/// - Matte espresso-charcoal vinyl record with concentric grooves & rotating paper record label
/// - Articulated brushed champagne tonearm smoothly pivots onto the grooves when playing and parks when paused
/// - Strictly foreground-only via StepFrame(timeSec, dt): zero motion or redraws in background!
/// </summary>
internal sealed class TurntableVisual : Canvas
{
    private readonly RotateTransform _platterRotate = new(0, 32, 32);
    private readonly RotateTransform _tonearmRotate = new(-24, 62, 11);
    private readonly Ellipse _labelDisc;
    private readonly Ellipse _pivotAccentDot;
    private readonly DropShadowEffect _platterShadow;

    private bool _isPlaying;
    private double _platterAngle;
    private double _armAngle = -24.0;

    public TurntableVisual()
    {
        Width = 74;
        Height = 68;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        ClipToBounds = false;

        // Recessed plinth well
        var well = new Ellipse
        {
            Width = 66,
            Height = 66,
            Fill = OpticalTheme.Brush("#EBE4D7"),
            Stroke = OpticalTheme.Brush("#DDD4C4"),
            StrokeThickness = 1
        };
        SetLeft(well, 0);
        SetTop(well, 1);
        Children.Add(well);

        // Rotating Vinyl Platter Group (centered at 32, 32 inside 64x64 canvas)
        var platterCanvas = new Canvas
        {
            Width = 64,
            Height = 64,
            RenderTransform = _platterRotate
        };

        _platterShadow = new DropShadowEffect
        {
            Color = OpticalTheme.ColorFromHex("#1A1613"),
            BlurRadius = 8,
            ShadowDepth = 2,
            Direction = 270,
            Opacity = 0.22
        };

        var vinylBase = new Ellipse
        {
            Width = 60,
            Height = 60,
            Effect = _platterShadow
        };
        var vinylFill = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        vinylFill.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#2E2A26"), 0.0));
        vinylFill.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#1A1715"), 0.55));
        vinylFill.GradientStops.Add(new GradientStop(OpticalTheme.ColorFromHex("#292522"), 1.0));
        vinylBase.Fill = vinylFill;
        vinylBase.Stroke = OpticalTheme.Brush("#3F3A35");
        vinylBase.StrokeThickness = 0.9;
        SetLeft(vinylBase, 2);
        SetTop(vinylBase, 2);
        platterCanvas.Children.Add(vinylBase);

        // Engraved concentric micro-grooves
        foreach (double d in new[] { 52.0, 46.0, 40.0, 34.0 })
        {
            var g = new Ellipse
            {
                Width = d,
                Height = d,
                Stroke = OpticalTheme.Brush("#3C3732"),
                StrokeThickness = 0.65,
                Opacity = 0.55
            };
            SetLeft(g, 32 - d * 0.5);
            SetTop(g, 32 - d * 0.5);
            platterCanvas.Children.Add(g);
        }

        // Subtle anisotropic sheen wedge so rotation is visibly tactile & hypnotic
        var sheenArc = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 32,32 L 10,14 A 28,28 0 0 1 26,4 Z M 32,32 L 54,50 A 28,28 0 0 1 38,60 Z"),
            Fill = OpticalTheme.Brush("#FFF6E8"),
            Opacity = 0.09
        };
        platterCanvas.Children.Add(sheenArc);

        // Center Paper Record Label (Terracotta Coral when playing, Warm Linen-Stone when idle)
        _labelDisc = new Ellipse
        {
            Width = 24,
            Height = 24,
            Fill = OpticalTheme.Brush("#C6BDB0")
        };
        SetLeft(_labelDisc, 20);
        SetTop(_labelDisc, 20);
        platterCanvas.Children.Add(_labelDisc);

        // Fine ivory ring + index notch on label (makes rotation unmistakably alive!)
        var labelRing = new Ellipse
        {
            Width = 17,
            Height = 17,
            Stroke = OpticalTheme.Brush("#FAF5EB"),
            StrokeThickness = 0.9,
            Opacity = 0.55
        };
        SetLeft(labelRing, 23.5);
        SetTop(labelRing, 23.5);
        platterCanvas.Children.Add(labelRing);

        var indexDot = new Ellipse
        {
            Width = 2.6,
            Height = 2.6,
            Fill = OpticalTheme.Brush("#FAF5EB"),
            Opacity = 0.9
        };
        SetLeft(indexDot, 30.7);
        SetTop(indexDot, 23.2);
        platterCanvas.Children.Add(indexDot);

        // Center Ivory Spindle & Pin
        var spindleRing = new Ellipse { Width = 7.5, Height = 7.5, Fill = OpticalTheme.Brush("#FAF6EE") };
        SetLeft(spindleRing, 28.25);
        SetTop(spindleRing, 28.25);
        platterCanvas.Children.Add(spindleRing);

        var pin = new Ellipse { Width = 3.2, Height = 3.2, Fill = OpticalTheme.Brush("#2B2724") };
        SetLeft(pin, 30.4);
        SetTop(pin, 30.4);
        platterCanvas.Children.Add(pin);

        SetLeft(platterCanvas, 1);
        SetTop(platterCanvas, 2);
        Children.Add(platterCanvas);

        // Articulated Brushed Champagne Tonearm (pivots around top-right gimbal at 62, 11)
        var armGroup = new Canvas
        {
            Width = 74,
            Height = 68,
            RenderTransform = _tonearmRotate
        };

        var armRod = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 62,11 L 60,36 L 51,46"),
            Stroke = OpticalTheme.Brush("#D8CFC0"),
            StrokeThickness = 2.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Effect = new DropShadowEffect
            {
                Color = OpticalTheme.ColorFromHex("#1C1917"),
                BlurRadius = 4,
                ShadowDepth = 1.5,
                Direction = 270,
                Opacity = 0.25
            }
        };
        armGroup.Children.Add(armRod);

        var armHighlight = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 62,11 L 60,36 L 51,46"),
            Stroke = OpticalTheme.Brush("#FFFBF2"),
            StrokeThickness = 0.9,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        armGroup.Children.Add(armHighlight);

        var headshell = new Border
        {
            Width = 7.5,
            Height = 11.5,
            CornerRadius = new CornerRadius(2.5),
            Background = OpticalTheme.Brush("#F7F2E8"),
            BorderBrush = OpticalTheme.Brush("#C5BBAE"),
            BorderThickness = new Thickness(0.9),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = new RotateTransform(40)
        };
        SetLeft(headshell, 46.5);
        SetTop(headshell, 41.5);
        armGroup.Children.Add(headshell);
        Children.Add(armGroup);

        // Tonearm Gimbal Pivot Base (stationary at 62, 11)
        var pivotBase = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = OpticalTheme.Brush("#F5EFE3"),
            Stroke = OpticalTheme.Brush("#D4CBB9"),
            StrokeThickness = 1.1,
            Effect = new DropShadowEffect
            {
                Color = OpticalTheme.ColorFromHex("#1C1917"),
                BlurRadius = 4,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.14
            }
        };
        SetLeft(pivotBase, 55);
        SetTop(pivotBase, 4);
        Children.Add(pivotBase);

        _pivotAccentDot = new Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = OpticalTheme.Brush("#B5ACA0")
        };
        SetLeft(_pivotAccentDot, 59.5);
        SetTop(_pivotAccentDot, 8.5);
        Children.Add(_pivotAccentDot);
    }

    public void SetPlaying(bool playing, bool snapImmediately)
    {
        _isPlaying = playing;
        _labelDisc.Fill = playing ? OpticalTheme.TerracottaActuatorBrush() : OpticalTheme.Brush("#C6BDB0");
        _pivotAccentDot.Fill = OpticalTheme.Brush(playing ? OpticalTheme.TerracottaHex : "#B5ACA0");

        if (snapImmediately)
        {
            _armAngle = playing ? 6.0 : -24.0;
            _tonearmRotate.Angle = _armAngle;
        }
    }

    public void StepFrame(double timeSec, double dt)
    {
        if (_isPlaying)
        {
            // Calm, authentic 33 1/3 RPM feel (~95 deg/sec smooth visual spin)
            _platterAngle = (_platterAngle + dt * 95.0) % 360.0;
            _platterRotate.Angle = _platterAngle;
        }

        double targetArm = _isPlaying ? 6.0 : -24.0;
        double armDiff = targetArm - _armAngle;
        if (Math.Abs(armDiff) > 0.05)
        {
            _armAngle += armDiff * (1.0 - Math.Exp(-9.5 * dt));
            _tonearmRotate.Angle = _armAngle;
        }
    }
}
