using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Image = System.Windows.Controls.Image;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace LanMediaController.UI;

/// <summary>Fixed vector layers keep the grooves and reflected light still as the label rotates.</summary>
public sealed class TurntableVisual : Border
{
    private const double W = 552, H = 300;
    private readonly RotateTransform _label = new(0, 158, 150);
    private readonly RotateTransform _arm = new(0, 321, 66);
    private readonly RotateTransform _needle = new(-43, 452, 152);
    private readonly Image _light;
    private bool _playing;
    private double ArmTarget => _playing ? 26 : 0;
    public bool NeedsAnimation => _playing || Math.Abs(_arm.Angle - ArmTarget) > 0.01;

    public TurntableVisual()
    {
        CornerRadius = new CornerRadius(16);
        Background = new DrawingBrush(Draw(Wood)) { Stretch = Stretch.Fill };
        var layers = new Grid { Width = W, Height = H, UseLayoutRounding = false, SnapsToDevicePixels = false };
        layers.Children.Add(Layer(Base));
        layers.Children.Add(Layer(Label, _label));
        layers.Children.Add(Layer(Arm, _arm));
        layers.Children.Add(Layer(dc => Line(dc, "#AC462D", 1.7, 452, 152, 452, 93), _needle));
        layers.Children.Add(Layer(Hardware));
        _light = Layer(dc =>
        {
            Circle(dc, 407, 208, 14, Glow("#B9FF9B32"));
            Circle(dc, 407, 208, 4.5, Ink("#FFBC54"));
            Circle(dc, 406, 207, 2.5, Ink("#FFF7B4"));
        });
        _light.Opacity = 0;
        layers.Children.Add(_light);
        Child = new Viewbox { Child = layers, Stretch = Stretch.Uniform };
    }

    public void SetPlaying(bool playing, bool snap)
    {
        _playing = playing;
        _light.Opacity = playing ? 1 : 0;
        if (snap) _arm.Angle = ArmTarget;
    }

    public void SetProgress(double ratio) => _needle.Angle = -43 + Math.Clamp(ratio, 0, 1) * 86;

    public void StepFrame(double dt)
    {
        if (_playing) _label.Angle = (_label.Angle + dt * 95) % 360;
        _arm.Angle += (ArmTarget - _arm.Angle) * (1 - Math.Exp(-9.5 * dt));
        if (Math.Abs(_arm.Angle - ArmTarget) < 0.01) _arm.Angle = ArmTarget;
    }

    private static Color ColorOf(string hex) => (Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
    private static SolidColorBrush Ink(string hex) => new(ColorOf(hex));

    private static LinearGradientBrush Shade(double angle, params string[] tones)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i < tones.Length; i++)
            brush.GradientStops.Add(new GradientStop(ColorOf(tones[i]), i / (tones.Length - 1.0)));
        brush.RelativeTransform = new RotateTransform(angle, 0.5, 0.5);
        return brush;
    }

    private static RadialGradientBrush Glow(string color) => new(ColorOf(color), Colors.Transparent);

    private static DrawingGroup Draw(Action<DrawingContext> paint)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(0, 0, W, H));
            paint(dc);
        }
        drawing.Freeze();
        return drawing;
    }

    private static Image Layer(Action<DrawingContext> paint, Transform? rotation = null) =>
        new() { Source = new DrawingImage(Draw(paint)), RenderTransform = rotation ?? Transform.Identity };

    private static void Circle(DrawingContext dc, double x, double y, double r, Brush fill) =>
        dc.DrawEllipse(fill, null, new Point(x, y), r, r);

    private static void Ring(DrawingContext dc, double x, double y, double r, string color, double width) =>
        dc.DrawEllipse(null, new Pen(Ink(color), width), new Point(x, y), r, r);

    private static void Line(DrawingContext dc, string color, double width, double x, double y, double x2, double y2) =>
        dc.DrawLine(new Pen(Ink(color), width), new Point(x, y), new Point(x2, y2));

    private static void Box(DrawingContext dc, double x, double y, double w, double h, double radius, Brush brush) =>
        dc.DrawRoundedRectangle(brush, null, new Rect(x, y, w, h), radius, radius);

    private static void Print(DrawingContext dc, string label, double x, double y, double size, string color)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size, Ink(color), 1);
        dc.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
    }

    private static void Wood(DrawingContext dc)
    {
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H), 16, 16));
        Box(dc, 0, 0, W, H, 16, Shade(84, "#B37B4F", "#976039", "#AD7046", "#885236", "#76462F"));
        var rand = new Random(12);
        for (int i = 0; i < 450; i++)
        {
            double x = rand.Next(-280, 508), y = rand.NextDouble() * H;
            double length = rand.Next(64, 750);
            double warp = 4 * Math.Sin(y / 17);
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                path.BeginFigure(new Point(x, y), false, false);
                path.BezierTo(new Point(x + length * .35, y + warp), new Point(x + length * .6, y - warp),
                              new Point(x + length, y + rand.NextDouble()), true, true);
            }
            dc.DrawGeometry(null, new Pen(Ink(i % 3 == 0 ? "#19FFD893" : "#19341208"), .3 + rand.NextDouble() * 1.4), curve);
        }
        Box(dc, 0, 0, W, H, 16, Shade(0, "#340F0000", "#05F5C190", "#00FFFFFF", "#280F0000"));
        dc.DrawRoundedRectangle(null, new Pen(Ink("#46FFDAAB"), 1), new Rect(2, 2, W - 4, H - 5), 15, 15);
        dc.Pop();
    }

    private static void Base(DrawingContext dc)
    {
        var steel = Shade(37, "#69665C", "#E3DFD2", "#ADA99A", "#FAF6EC", "#787769");
        foreach (var x in new[] { 17, 535 })
        foreach (var y in new[] { 17, 283 })
        {
            Circle(dc, x, y, 3.6, Ink("#502C19"));
            Circle(dc, x, y, 3, steel);
            Line(dc, "#5D554A", 1, x - 1.8, y + 1.8, x + 1.8, y - 1.8);
        }

        Circle(dc, 158, 155, 140, Ink("#62251107"));
        Circle(dc, 158, 151, 140, Ink("#261F1C"));
        Circle(dc, 158, 150, 138, steel);
        Circle(dc, 158, 150, 134, Ink("#111514"));
        Ring(dc, 158, 150, 132, "#555550", 1);
        Circle(dc, 158, 150, 129, Shade(52, "#131619", "#272928", "#0A0F10", "#1E2223", "#101315"));
        for (int r = 49; r < 129; r += 2)
            Ring(dc, 158, 150, r, r % 11 == 0 ? "#8E7D807D" : "#65676A69", r % 11 == 0 ? 1.2 : .6);

        dc.PushClip(new EllipseGeometry(new Point(158, 150), 129, 129));
        for (int i = 0; i < 2; i++)
        {
            dc.PushTransform(new RotateTransform(180 * i - 30, 158, 150));
            dc.DrawGeometry(Shade(0, "#00E4F1F2", "#1FE4F1F2", "#54E4F1F2", "#20E4F1F2", "#00E4F1F2"), null,
                Geometry.Parse("M158 150 L85 12 L231 12 Z"));
            dc.Pop();
        }
        dc.Pop();
        Ring(dc, 158, 150, 46, "#817674", .7);

        Circle(dc, 321, 68, 30, Ink("#55241008"));
        Circle(dc, 321, 66, 29, Ink("#2D2C27"));
        Circle(dc, 321, 66, 26, steel);
        Circle(dc, 321, 66, 22, Ink("#262D29"));
        Box(dc, 309, 160, 24, 12, 3, Ink("#252921"));
        Box(dc, 307, 162, 28, 4, 2, steel);

        // Backlit progress gauge. Its needle follows actual track position.
        Box(dc, 371, 50, 162, 201, 12, Ink("#6627160B"));
        Box(dc, 371, 47, 162, 201, 12, Shade(75, "#4B5149", "#232B27", "#17201D"));
        Box(dc, 383, 64, 138, 102, 8, Ink("#111614"));
        Box(dc, 387, 68, 130, 94, 5, Shade(90, "#C59965", "#FFE3A5", "#FCE8BC", "#D7B980"));
        Print(dc, "T R A C K    %", 452, 80, 9, "#60472D");
        for (int i = 0; i <= 20; i++)
        {
            var a = (-43 + i * 4.3) * Math.PI / 180;
            var dx = Math.Sin(a);
            var dy = -Math.Cos(a);
            var length = i % 5 == 0 ? 8 : 4;
            Line(dc, i > 16 ? "#B1482B" : "#554C35", i % 5 == 0 ? 1.5 : .8,
                452 + 60 * dx, 152 + 60 * dy, 452 + (60 - length) * dx, 152 + (60 - length) * dy);
            if (i % 5 == 0)
                Print(dc, (i * 5).ToString(), 452 + 43 * dx, 152 + 43 * dy, 8.5, "#4D412E");
        }
        Line(dc, "#617165", .8, 390, 184, 514, 184);
        Circle(dc, 407, 208, 7, Ink("#101613"));
        Circle(dc, 407, 208, 4.5, Ink("#90532C"));
        Print(dc, "33 ⅓   RPM", 464, 207, 14, "#EFE2C8");
        for (var i = 0; i < 10; i++)
            Box(dc, 398 + i * 11, 226, 7, 3, 1, Ink("#0C1310"));
    }

    private static void Label(DrawingContext dc)
    {
        Circle(dc, 158, 150, 43, Shade(90, "#E98845", "#F4B55F"));
        dc.PushClip(new EllipseGeometry(new Point(158, 150), 42, 42));
        Circle(dc, 158, 139, 17, Ink("#FFE4A0"));
        dc.DrawGeometry(Ink("#B6482F"), null, Geometry.Parse("M113 147 L130 133 L141 144 L148 138 L170 155 L114 159 Z"));
        dc.DrawGeometry(Ink("#225447"), null, Geometry.Parse("M112 155 L130 148 L154 156 L178 137 L204 154 V200 H112 Z"));
        for (int i = 0; i < 4; i++)
            Line(dc, "#E79B4A", 1.7, 113, 158 + i * 4, 204, 158 + i * 4);
        Print(dc, "V I N Y L", 158, 179, 7.5, "#FFE6C6");
        dc.Pop();
        Ring(dc, 158, 150, 40, "#92FFE9C2", .8);
    }

    private static void Arm(DrawingContext dc)
    {
        Box(dc, 308, 21, 26, 32, 5, Shade(0, "#393D3B", "#95958A", "#414443"));
        for (int i = 0; i < 6; i++)
            Line(dc, "#413F39", 1, 309, 24 + i * 3, 333, 24 + i * 3);
        var arm = Geometry.Parse("M321 48 V189 Q321 199 315 209 L302 232");
        dc.PushTransform(new TranslateTransform(3, 5));
        dc.DrawGeometry(null, new Pen(Ink("#5B0F0A0B"), 12), arm);
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Ink("#645C50"), 10), arm);
        dc.DrawGeometry(null, new Pen(Ink("#DAD6C8"), 8), arm);
        dc.PushTransform(new TranslateTransform(-1.5, 0));
        dc.DrawGeometry(null, new Pen(Ink("#FFFDF6"), 2.4), arm);
        dc.Pop();
        dc.PushTransform(new RotateTransform(30, 303, 230));
        Box(dc, 293, 214, 20, 33, 4, Ink("#191F1C"));
        Box(dc, 295, 217, 16, 25, 2, Shade(0, "#414743", "#2B312A"));
        Box(dc, 295, 241, 16, 6, 1.5, Ink("#E87B38"));
        Box(dc, 310, 220, 14, 3, 1, Ink("#E3DCCB"));
        Circle(dc, 303, 224, 2, Ink("#B9B6A7"));
        dc.Pop();
    }

    private static void Hardware(DrawingContext dc)
    {
        var chrome = Shade(30, "#84837A", "#FFFEF3", "#A6A493", "#D9D3C9", "#64645C");
        Circle(dc, 158, 150, 6, Ink("#171B18"));
        Circle(dc, 158, 150, 4, chrome);
        Circle(dc, 321, 66, 16, Ink("#383D37"));
        Circle(dc, 321, 66, 14, chrome);
        Circle(dc, 321, 66, 10, Ink("#585A50"));
        Circle(dc, 321, 66, 9, chrome);
        Box(dc, 426, 145, 52, 17, 3, Ink("#302F25"));
        Circle(dc, 452, 153, 5, chrome);
    }
}
