using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using static System.Math;
using V = System.Numerics.Vector3;
using UV = System.Windows.Point;

namespace LanMediaController.UI;

/// <summary>Y up, the shore at Y=0, and Z positive towards the spectator.
/// A small texture palette gives each triangle baked directional light in one draw call.</summary>
internal sealed class IslandModel
{
    internal const float Lantern = 302;
    private readonly Random _rng = new(174);
    private readonly MeshGeometry3D _mesh = new();
    private readonly Dictionary<int, UV> _palette = new();
    private readonly int[] _pixels = new int[256 * 256];
    private readonly int _sky;
    private readonly V _sun;
    private const int Iron = 0x25273A, Chalk = 0xFFE2C4, Red = 0xCC4433, Glass = 0xFFCF72;
    private const float Tau = MathF.Tau;

    public IslandModel(int sky)
    {
        _sky = sky;
        _sun = V.Normalize(new V(-1, sky == 2 ? 1 : .54f, -.43f));
    }

    private float R(float a, float b) => a + _rng.NextSingle() * (b - a);

    private UV Tint(int color, float light)
    {
        V c = new(color >> 16, (color >> 8) & 255, color & 255);
        if (color == Glass || color == 0xFFFCE2) { /* luminaires */ }
        else
        {
            var ambient = _sky switch
            {
                1 => new V(.23f, .36f, .55f),
                2 => new V(.63f, .78f, .89f),
                _ => new V(.51f, .44f, .56f)
            };
            var key = _sky switch
            {
                1 => new V(.38f, .58f, .65f),
                2 => new V(.6f, .48f, .36f),
                _ => new V(.93f, .53f, .24f)
            };
            c = c * (ambient + light * key) + new V(5, 8, 22);
            if (_sky == 0) c += new V(55, 19, 6) * light * light;
        }
        int rgb = ((int)Min(c.X, 255) << 16) | ((int)Min(c.Y, 255) << 8) | (int)Min(c.Z, 255);
        if (_palette.TryGetValue(rgb, out var uv)) return uv;
        int i = _palette.Count;
        _pixels[i] = rgb;
        uv = new UV(((i % 256) + .5) / 256, (i / 256 + .5) / 256);
        _palette.Add(rgb, uv);
        return uv;
    }

    private void Face(V a, V b, V c, int color, float? shade = null)
    {
        var normal = V.Cross(b - a, c - a);
        if (normal.LengthSquared() < .00001f) return;
        var uv = Tint(color, shade ?? Max(0, V.Dot(V.Normalize(normal), _sun)));
        void Add(V p)
        {
            _mesh.TriangleIndices.Add(_mesh.Positions.Count);
            _mesh.Positions.Add(new Point3D(p.X, p.Y, p.Z));
            _mesh.TextureCoordinates.Add(uv);
        }
        Add(a); Add(b); Add(c);
    }

    private void Quad(V a, V b, V c, V d, int color, float? shade = null)
    {
        Face(a, b, c, color, shade); Face(a, c, d, color, shade);
    }

    private void Box(float x, float y, float z, float w, float h, float depth, int color)
    {
        V p = new(x - w / 2, y, z - depth / 2), a = new(w, 0, 0), b = new(0, h, 0), c = new(0, 0, depth);
        Quad(p + c, p + a + c, p + a + b + c, p + b + c, color);
        Quad(p, p + c, p + b + c, p + b, color);
        Quad(p + a + c, p + a, p + a + b, p + a + b + c, color);
        Quad(p + b + c, p + b + a + c, p + b + a, p + b, color);
        Quad(p + a, p, p + b, p + a + b, color);
    }

    private static V Ring(V p, float r, float theta) => p + new V(MathF.Cos(theta) * r, 0, MathF.Sin(theta) * r);

    private void Drum(float x, float y, float z, float bottom, float top, float h, int color, int n = 24)
    {
        var lo = new V(x, y, z);
        var hi = lo + V.UnitY * h;
        for (int i = 0; i < n; i++)
        {
            float a = i * Tau / n, b = (i + 1) * Tau / n;
            var u = Ring(hi, top, a); var v = Ring(hi, top, b);
            Quad(Ring(lo, bottom, b), Ring(lo, bottom, a), u, v, color);
            if (top > 0) Face(hi, v, u, color);
        }
    }

    private void Tower()
    {
        Drum(0, 104, 0, 46, 44, 8, 0x454454);
        Drum(0, 111, 0, 40, 39, 6, Chalk);
        Drum(0, 117, 0, 36, 32, 45, Chalk);
        Drum(0, 162, 0, 32, 28, 45, Red);
        Drum(0, 207, 0, 28, 22, 65, Chalk);
        Drum(0, 269, 0, 22, 29, 6, 0x635658);
        Drum(0, 275, 0, 33, 33, 5, Iron);
        Drum(0, 280, 0, 21, 20, 10, Red);
        for (int i = 0; i < 16; i++)
        {
            var p = Ring(V.Zero, 31, i * Tau / 16);
            Drum(p.X, 280, p.Z, .8f, .75f, 13, Iron, 5);
        }
        foreach (float y in new[] { 286f, 292f })
            Drum(0, y, 0, 32, 32, 1.25f, Iron, 16);
        Drum(0, 291, 0, 17, 17, 22, Glass);
        for (int i = 0; i < 8; i++)
        {
            var p = Ring(V.Zero, 18, i * Tau / 8);
            Drum(p.X, 290, p.Z, 1.5f, 1.5f, 25, Iron, 5);
        }
        Drum(0, 313, 0, 24, 23, 4, Iron);
        Drum(0, 317, 0, 24, 4, 16, Red);
        Drum(0, 332, 0, 4, 3, 5, Iron);
        Drum(0, 336, 0, 1.3f, .8f, 20, Iron, 6);
        Box(0, 117, 34, 15, 25, 5, Iron);
        Box(0, 117, 37, 10, 20, 1, 0x78352D);
        foreach (var y in new[] { 151, 195, 238 })
        {
            float z = 36 - (y - 117) * .09f;
            Box(0, y, z, 9, 15, 3, Iron);
            Box(0, y + 2, z + 1.65f, 5, 10, 1, Glass);
            Box(0, y - 1, z + 1, 12, 2, 5, 0x524655);
            Box(-z, y + 10, 1, 2, 12, 6, Iron);
        }
    }

    private void House(float x, float y, float z, float s)
    {
        float w = 68 * s, h = 33 * s, d = 42 * s;
        Box(x, y, z, w, h, d, Chalk);
        Box(x, y - 5, z, w + 5, 6, d + 4, 0x362938);
        var peak = new V(x, y + h + 20 * s, z);
        var right = new V(w / 2 + 5, 0, 0);
        var front = new V(0, -22 * s, d / 2 + 6);
        var back = new V(0, -22 * s, -d / 2 - 6);
        Quad(peak - right + front, peak + right + front, peak + right, peak - right, Red, .19f);
        Quad(peak - right, peak + right, peak + right + back, peak - right + back, Red);
        Face(peak - right, peak - right + front, peak - right + back, Chalk, .83f);
        Box(x + w * .27f, y + h, z - 4, 8 * s, 28 * s, 9 * s, Iron);
        Box(x - 6 * s, y, z + d / 2, 14 * s, 23 * s, 2, Iron);
        foreach (float offset in new[] { -24f, 19f })
        {
            Box(x + offset * s, y + 10 * s, z + d / 2, 13 * s, 14 * s, 3, Iron);
            Box(x + offset * s, y + 11 * s, z + d / 2 + 2, 10 * s, 11 * s, 1, Glass);
            Box(x + offset * s, y + 11 * s, z + d / 2 + 3, 1.4f, 11 * s, 1, Iron);
        }
    }

    private void Pine(float x, float y, float z, float h)
    {
        Drum(x, y, z, h * .031f, h * .01f, h * .9f, 0x322634, 5);
        int color = _rng.Next(3) switch { 0 => 0x172935, 1 => 0x133B42, _ => 0x245047 };
        for (int k = 0; k < 5; k++)
        {
            float r = h * (.175f - k * .024f);
            var top = new V(x, y + (.56f + .11f * k) * h, z);
            var center = new V(x, y + (.14f + .145f * k) * h, z);
            V PointAt(int i) => Ring(center, r * R(.65f, 1.25f), i * Tau / 9) + V.UnitY * R(-.055f, .05f) * h;
            var first = PointAt(0); var prev = first;
            for (int j = 1; j <= 9; j++)
            {
                var next = j == 9 ? first : PointAt(j);
                Face(top, next, prev, color);
                prev = next;
            }
        }
    }

    private void Rock(float x, float y, float z, float w, float h, int color)
    {
        int n = 6;
        var a = new V[n]; var b = new V[n]; var c = new V[n];
        var top = new V(x + R(-.24f, .24f) * w, y + h, z);
        for (int i = 0; i < n; i++)
        {
            float angle = Tau * i / n;
            a[i] = Ring(new V(x, y, z), w * R(.8f, 1.2f), angle);
            b[i] = Ring(new V(x, y + R(.3f, .7f) * h, z), w * R(.78f, 1.03f), angle);
            c[i] = Ring(top, w * R(.35f, .8f), angle) + V.UnitY * R(-.18f, 0) * h;
        }
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Quad(a[j], a[i], b[i], b[j], color);
            Quad(b[j], b[i], c[i], c[j], color);
            Face(c[i], top, c[j], color);
        }
    }

    private void Shore()
    {
        int[] colors = { 0x313049, 0x392F40, 0x584854, 0x483440, 0x4C3849, 0x282939 };
        int Stone() => colors[_rng.Next(colors.Length)];
        for (int i = -3; i < 6; i++)
        {
            float x = i * 48;
            float h = 110 - Abs(i) * 11;
            Rock(x, -8, 0, 78, h + 6, Stone());
            Rock(x, h - 13, -8, 64, 16, 0x72533B);
            for (int j = 0; j < 4; j++)
                Rock(x + R(-23, 23), -6, 47 + j * 15, R(25, 45), h * R(.83f, 1.12f) - j * 12, Stone());
        }
        for (int j = 0; j < 58; j++)
        {
            float x = R(-243, 340);
            Rock(x, -7, R(100, 146), R(7, 30), R(9, 35), Stone());
        }
        for (int i = 0; i < 28; i++)
        {
            float x = R(100, 289);
            Pine(x, 99 - x * .23f, R(-52, 25), R(35, 130));
        }
        for (int i = 0; i < 9; i++)
            Pine(R(-184, -119), R(59, 73), R(-28, 20), R(37, 86));
        for (int i = 0; i < 6; i++)
            Pine(R(39, 87), 90, R(-50, 4), R(72, 109));
        House(-78, 91, 3, .95f);
        House(86, 91, 42, .75f);
        Tower();

        // Timber landing and handrail.
        Box(-153, 19, 123, 140, 5, 29, 0x5E3C32);
        for (int i = 0; i < 7; i++)
        {
            Box(-220 + i * 22, -3, 136, 4, 32, 4, 0x352637);
            Box(-220 + i * 22, 27, 136, 5, 2, 5, 0xAE8264);
        }
        for (int i = 0; i < 5; i++)
        {
            Box(-124 + i * 22, 86 + i * 4, 39, 2, 16, 2, Iron);
            Box(-124 + i * 22, 101 + i * 4, 39, 3, 4, 3, Glass);
        }
    }

    public GeometryModel3D Build()
    {
        Shore();
        return Finish();
    }

    internal GeometryModel3D Sailboat()
    {
        // A curved mainsail and jib sharing a single mast, with a keel below the waterline.
        Box(-4, 3, 0, 1.6f, 77, 1.6f, Iron);
        Box(-16, 13, 0, 28, 1.6f, 1.8f, Iron);
        V luff = new(-5, 74, 0);
        for (int i = 0; i < 8; i++)
        {
            float t = i / 8f, u = (i + 1) / 8f;
            V Hem(float k) => new(-5 - 26 * k, 15 + 2 * k, -6 * MathF.Sin(k * MathF.PI));
            Face(luff, Hem(t), Hem(u), Chalk, .54f + .58f * t);
            V Jib(float k) => new(-1 + 31 * k, 13 - 3 * k, 4 * MathF.Sin(k * MathF.PI));
            Face(new V(-2, 68, 0), Jib(t), Jib(u), 0xFFC580, 1.05f - .58f * t);
        }
        Face(new V(-4, 80, 0), new V(-4, 72, 0), new V(-23, 75, 1), 0xFF6742, .75f);
        Quad(new V(-34, 10, 1), new V(-25, 0, 2), new V(20, 0, 2), new V(36, 12, 1), Iron);
        Quad(new V(-34, 10, 2), new V(-32, 7, 3), new V(32, 9, 3), new V(36, 12, 2), Red, .8f);
        Box(-19, 5, 3, 2, 2, 1, Glass);
        Box(-14, 5, 3, 2, 2, 1, Glass);
        return Finish();
    }

    private GeometryModel3D Finish()
    {
        var texture = BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgr32, null, _pixels, 1024);
        var brush = new ImageBrush(texture) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new System.Windows.Rect(0, 0, 1, 1) };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        Material material = new DiffuseMaterial(brush);
        var model = new GeometryModel3D(_mesh, material) { BackMaterial = material };
        model.Freeze();
        return model;
    }
}
