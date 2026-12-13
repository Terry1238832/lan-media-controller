using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using static System.Math;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace LanMediaController.UI;

public sealed class Coast : Grid
{
    internal static readonly string[] Names = { "落日航线", "极光之夜", "晴空海岸" };
    private static readonly string[] Images = { "Amber", "Polar", "Blue" };
    private readonly OrthographicCamera _camera = new() { NearPlaneDistance = 10, FarPlaneDistance = 5000 };
    private readonly ModelVisual3D _land = new();
    private readonly Viewport3D _viewport = new() { ClipToBounds = false };
    private readonly ModelVisual3D _boat = new();
    private readonly AxisAngleRotation3D _roll = new(new Vector3D(0, 0, 1), 0);
    private readonly TranslateTransform3D _boatOffset = new();
    private double _phase, _ratio, _scale;
    internal Point BoatCenter { get; private set; }
    internal bool Dragging { get; set; }
    private readonly Atmosphere _light = new();
    private readonly Border _shadow = new();
    private readonly TranslateTransform3D _translate = new();
    private readonly AxisAngleRotation3D _yaw = new(new Vector3D(0, 1, 0), 0);
    private readonly GeometryModel3D?[] _models = new GeometryModel3D?[3];
    private readonly Border _sky = new();
    private double _target, _position;
    internal int StyleIndex { get; private set; } = -1;
    private const double Tilt = .147;

    public Coast()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        _viewport.Camera = _camera;
        _viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
        _viewport.Children.Add(_land);
        _boat.Content = new IslandModel(0).Sailboat();
        _boat.Transform = new Transform3DGroup { Children = { new RotateTransform3D(_roll), _boatOffset } };
        _viewport.Children.Add(_boat);
        _land.Transform = new Transform3DGroup { Children = { new RotateTransform3D(_yaw), _translate } };
        _shadow.Background = new RadialGradientBrush(Color.FromArgb(220, 8, 14, 32), Colors.Transparent);
        Children.Add(_sky);
        Children.Add(_shadow);
        Children.Add(_viewport);
        Children.Add(_light);
        SizeChanged += (_, _) => LayoutView();
        ChangeScene(0);
    }

    internal void ChangeScene(int index)
    {
        if (index == StyleIndex || index < 0 || index >= Images.Length) return;
        var image = new BitmapImage(new Uri($"pack://application:,,,/LanMediaController;component/Scenes/{Images[index]}.jpg"));
        _sky.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        StyleIndex = index;
        _light.Scene = index;
        _land.Content = _models[index] ??= new IslandModel(index).Build();
        _light.InvalidateVisual();
    }

    private void LayoutView()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        double scale = Min(w / 1350, h / 940);
        _scale = scale;
        SetPosition(_ratio);
        double anchorX = w * .783, anchorY = h * .565;
        _camera.Width = w / scale;
        _camera.Position = new Point3D(0, 1600 * Sin(Tilt), 1600 * Cos(Tilt));
        _camera.LookDirection = new Vector3D(0, -Sin(Tilt), -Cos(Tilt));
        _camera.UpDirection = new Vector3D(0, Cos(Tilt), -Sin(Tilt));
        _translate.OffsetX = (anchorX - w / 2) / scale;
        _translate.OffsetY = (h / 2 - anchorY) / scale / Cos(Tilt);
        _light.Lamp = new Point(anchorX, anchorY - IslandModel.Lantern * Cos(Tilt) * scale);
        _light.Scale = scale;
        _shadow.Width = 680 * scale;
        _shadow.Height = 144 * scale;
        _shadow.RenderTransform = new TranslateTransform(anchorX - w / 2 + 32 * scale, anchorY - h / 2 + 26 * scale);
        _light.InvalidateVisual();
    }

    internal static double ProgressAt(double x, double width) => Math.Clamp((x / Max(1, width) - .115) / .455, 0, 1);

    internal void SetPosition(double ratio)
    {
        _ratio = Math.Clamp(ratio, 0, 1);
        if (_scale <= 0) return;
        double x = ActualWidth * (.115 + _ratio * .455);
        double y = ActualHeight * (ActualHeight < 540 ? .535 : .566) + _scale * 1.4 * Sin(_phase * 1.21);
        BoatCenter = new Point(x, y - 33 * _scale);
        _boatOffset.OffsetX = (x - ActualWidth / 2) / _scale;
        _boatOffset.OffsetY = (ActualHeight / 2 - y) / _scale / Cos(Tilt);
        _light.Boat = new Point(x, y);
        _light.Guides = Dragging;
        _light.InvalidateVisual();
    }

    internal void Look(double normalizedX) => _target = Math.Clamp(normalizedX, -1, 1) * 7;
    internal void Advance(double dt, bool playing)
    {
        _position += (_target - _position) * (1 - Exp(-dt * 4));
        if (Abs(_position - _yaw.Angle) > .05) _yaw.Angle = _position;
        _phase += dt;
        _roll.Angle = 2.4 * Sin(_phase * 1.64);
        SetPosition(_ratio);
        _light.Advance(dt, playing);
    }

    // The beam is tied to the projected lantern. Only this lightweight layer redraws at rest.
    private sealed class Atmosphere : FrameworkElement
    {
        private readonly record struct Crest(double X, double Depth, double Phase, double Length);
        private readonly Crest[] _crests;
        private readonly Pen[] _glints = new Pen[12];
        private readonly Pen _bird = new(new SolidColorBrush(Color.FromRgb(35, 32, 57)), 1.75) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        private readonly Brush _bloom = new RadialGradientBrush(Color.FromArgb(225, 255, 207, 113), Colors.Transparent);
        private double _t;
        private bool _playing;
        public Point Lamp, Boat;
        public bool Guides;
        public double Scale;
        public int Scene;

        public Atmosphere()
        {
            var rng = new Random(18);
            _crests = Enumerable.Range(0, 240).Select(i => new Crest(
                (rng.NextDouble() - .5) * (i < 150 ? .19 : 1.24), rng.NextDouble(), rng.NextDouble() * 20, rng.NextDouble() * 14 + 2)).ToArray();
            for (int i = 0; i < _glints.Length; i++)
            {
                _glints[i] = new Pen(new SolidColorBrush(Color.FromArgb((byte)(i * 17), 255, 245, 217)), 1.1);
                _glints[i].Freeze();
            }
        }

        public void Advance(double dt, bool playing)
        {
            _t += dt;
            _playing = playing;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || Scale <= 0) return;
            double sceneWidth = Max(w, 1.6 * h);
            double origin = w * .5 + .031 * sceneWidth;
            foreach (var g in _crests)
            {
                var x = origin + g.X * sceneWidth * (.62 + g.Depth);
                double y = h * (.519 + .21 * g.Depth) + 2 * Sin(_t * 1.12 + g.Phase);
                double strength = Pow(Max(0, Sin(g.Phase * 11 + _t * 1.6 + g.Depth)), 5) * (.92 - .64 * g.Depth);
                int i = (int)(11 * strength * Max(.12, 1 - Abs(g.X) * 5));
                if (i < 1 || (x > w * .63 && y < h * .606)) continue;
                double length = Scale * g.Length * (g.Depth + .3);
                dc.DrawLine(_glints[i], new Point(x - length, y), new Point(x + length, y));
            }
            if (Guides)
                dc.DrawLine(_glints[9], new Point(.115 * w, Boat.Y + 4), new Point(.57 * w, Boat.Y + 4));
            for (int j = 0; j < 14; j++)
            {
                double x0 = Boat.X + Scale * (5 * Sin(j * 7.33 + _t * 1.6) - 4);
                double y0 = Boat.Y + Scale * (2 + j * 2.5);
                double half = Scale * (18 - j) * (.7 + .34 * Sin(j * 3.6 + _t));
                dc.DrawLine(j < 4 ? _bird : _glints[5 - j / 3], new Point(x0 - half, y0), new Point(x0 + half, y0));
            }
            double aim = -Cos(_t * .36 + .46);
            double span = Scale * Min(630, w / Scale * .63) * aim;
            double f = Lamp.Y + Scale * (18 + 55 * Sin(_t * .36 + .46));
            var light = new LinearGradientBrush
            {
                StartPoint = new Point(span > 0 ? 0 : 1, .5),
                EndPoint = new Point(span > 0 ? 1 : 0, .5)
            };
            byte intensity = (byte)((Scene == 2 ? 50 : 125) * Min(1, Abs(aim) * 4));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(intensity, 255, 235, 163), 0));
            light.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(intensity * .27), 255, 224, 165), .56));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 224, 165), 1));
            var cone = new StreamGeometry();
            using (var p = cone.Open())
            {
                p.BeginFigure(new Point(Lamp.X, Lamp.Y - 5 * Scale), true, true);
                p.LineTo(new Point(Lamp.X + span, f - 55 * Scale), true, false);
                p.LineTo(new Point(Lamp.X + span, f + 55 * Scale), true, false);
                p.LineTo(new Point(Lamp.X, Lamp.Y + 5 * Scale), true, false);
            }
            dc.DrawGeometry(light, null, cone);
            double r = Scale * (34 + (_playing ? 6 : 0) + 4 * Sin(_t * 1.4));
            dc.DrawEllipse(_bloom, null, Lamp, r, r);
            dc.DrawEllipse(System.Windows.Media.Brushes.LightYellow, null, Lamp, 4 * Scale, 4 * Scale);
            for (int j = 0; j < 7; j++)
            {
                double phase = (_t * .016 + .29 + j * .023) % 1.25;
                double x = w * (phase - .12);
                double y = h * (.295 + .032 * Sin(j * 4.05) + .014 * Cos(_t * .42 + 2 * j));
                double s = Scale * (.42 + .32 * Abs(Sin(j * 5 + 2)));
                var a = new StreamGeometry();
                double wing = -4 + 4 * Sin(_t * 2.56 + 2.52 * j);
                using (var p = a.Open())
                {
                    p.BeginFigure(new Point(x - 12 * s, y + wing * s), false, false);
                    p.QuadraticBezierTo(new Point(x - 4 * s, y - 5 * s), new Point(x, y), true, false);
                    p.QuadraticBezierTo(new Point(x + 4 * s, y - 7 * s), new Point(x + 12 * s, y + wing * s - 2 * s), true, false);
                }
                dc.DrawGeometry(null, _bird, a);
            }
        }
    }
}
