// Offline sky and water plates. All distances are normalized to the height of the sky.
using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.MathF;
using V = System.Numerics.Vector3;

static class Horizon
{
    const float Sea = .51f, Sun = .531f;
    static int width, height;
    static int style;
    static readonly string[] names = { "Amber", "Polar", "Blue" };
    static V[] pixels;
    static readonly V[][] colors =
    {
        new V[]{new(19,27,65),new(87,75,125),new(215,104,114),new(255,166,90),new(255,202,134)},
        new V[]{new(4,9,39),new(14,37,72),new(34,78,113),new(72,136,152),new(150,195,197)},
        new V[]{new(34,75,134),new(57,129,188),new(91,178,214),new(163,215,229),new(255,224,192)}
    };

    static float Clamp(float s) => Math.Clamp(s, 0, 1);
    static float Smooth(float a, float b, float s) { float t = Clamp((s - a) / (b - a)); return t * t * (3 - 2 * t); }
    static float Mix(float a, float b, float t) => a + (b - a) * t;
    static V Blend(V a, V b, float t) => V.Lerp(a, b, Clamp(t));
    static float Hash(int x, int y)
    {
        uint h = unchecked((uint)x * 0x9E3779B1u + (uint)y * 0x1b873593u);
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu;
        return (h ^ (h >> 16)) / 4294967296f;
    }
    static float Noise(float x, float y)
    {
        int i = (int)Floor(x), j = (int)Floor(y);
        float u = x - i, v = y - j;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
        return Mix(Mix(Hash(i, j), Hash(i + 1, j), u), Mix(Hash(i, j + 1), Hash(i + 1, j + 1), u), v);
    }
    static float Fbm(float x, float y, int octaves = 6)
    {
        float result = 0, weight = .51f;
        for (int i = 0; i < octaves; i++)
        {
            result += Noise(x, y) * weight;
            weight *= .505f;
            (x, y) = (1.92f * x - .79f * y + 5, .79f * x + 1.92f * y + 8);
        }
        return result;
    }

    static V Sky(float x, float y)
    {
        float dx = 1.6f * (x - Sun), dy = y - (style == 0 ? .391f : .288f), d = Sqrt(dx * dx + dy * dy);
        float light = Exp(-d * 3.9f);
        var stops = colors[style];
        float s = Clamp(y / Sea) * 3.999f;
        int i = (int)s;
        V c = Blend(stops[i], stops[i + 1], s - i);
        bool amber = style == 0, polar = style == 1;
        c += (amber ? new V(90, 52, 12) : new V(85, 80, 75)) * light;
        if (polar)
        {
            float u = x + .17f * y;
            float wave = .16f + .07f * Sin(8 * u - 2) + .046f * Sin(17 * u - 3) + .057f * Fbm(12 * u, 7, 4);
            float a = wave - y;
            float band = Exp(-Abs(a) * (a > 0 ? 11 : 80)) * (.5f + .57f * Fbm(u * 170, 13, 3)) * (.58f + .48f * Sin(x * 9 - 1));
            c += Blend(new V(38, 207, 151), new V(104, 34, 192), a * 6) * band;
            c += new V(53, 132, 134) * Exp(-Abs(a - .087f) * (a > .087f ? 16 : 85)) * (.4f + .6f * Noise(u * 160, 11)) * Smooth(.1f, .55f, x);
        }
        if (style != 2)
        {
            int ix = (int)(x * 391), iy = (int)(y * 243);
            float star = Hash(ix, iy);
            if (star > .987f)
            {
                float a = x * 391 - ix - .2f - .6f * Hash(ix + 8, iy), b = y * 243 - iy - .2f - .6f * Hash(ix, iy + 17);
                c += new V(229, 235, 252) * Exp(-(a * a + b * b) * (44 + Hash(ix, iy + 35) * 250)) * Smooth(polar ? .44f : .23f, .07f, y);
            }
        }

        float radius = amber ? .068f : polar ? .039f : .048f;
        c += (amber ? new V(70, 70, 30) : new V(70, 65, 61)) * Exp(-Abs(d - radius) * 29);
        V orb = amber ? new V(255, 250, 203) : polar ? new V(237, 247, 255) : new V(255, 255, 248);
        c = Blend(c, orb, Smooth(radius + .0005f, radius - .0005f, d));
        if (polar && d < radius)
            c -= new V(55, 48, 41) * Smooth(.42f, .67f, Fbm(78 * x, 78 * y));

        // Two warped layers produce sunlit cloud banks and thin, streaky cirrus.
        float q = Fbm(4 * x, 4 * y + 6, 4);
        float p = Fbm(6 * x + q * .7f, 18 * y + q * 1.8f + style * 36, 7);
        float edge = Abs(x - .53f) * .26f + Abs(y - .33f) * .08f;
        float density = p + edge - .65f - .12f * light;
        float haze = Smooth(.51f, .72f, Fbm(x * 4, 77 * y + 4 * q, 5) + .03f);
        V shade = amber ? Blend(new V(33, 34, 77), new V(197, 78, 87), y * 2) : polar ? new V(18, 34, 75) : new V(166, 208, 232);
        var edgeLight = amber ? new V(255, 151, 107) : polar ? new V(66, 109, 147) : new V(255, 249, 232);
        float rim = Smooth(.11f, -.015f, density) * (.4f + 1.2f * light);
        c = Blend(c, Blend(shade, edgeLight, rim), Smooth(-.07f, .067f, density) * (polar ? .5f : .86f));
        c = Blend(c, edgeLight, haze * (polar ? .08f : .37f));
        if (amber) c += new V(32, 21, 1) * Smooth(.29f, .5f, y) * Exp(-Abs(dx) * 1.7f);
        return c;
    }

    static void Column(int ix)
    {
        float x = (float)ix / width;
        var silhouette = new float[5];
        for (int k = 0; k < 5; k++)
        {
            float edge = Abs(x - .54f);
            float crags = Fbm(x * (9 + k * 4), 19.7f * k + style * 7 + 1, 8);
            float h = Max(.001f, .034f + edge * edge * .6f + .23f * (crags - .42f) - k * .021f);
            h *= Smooth(.035f, .31f, edge + .14f - k * .047f);
            silhouette[k] = Sea - h + .004f * k;
        }
        for (int iy = 0; iy <= height * Sea + 1; iy++)
        {
            float y = (float)iy / height;
            var c = Sky(x, y);
            for (int k = 0; k < 5; k++)
            {
                if (y < silhouette[k]) continue;
                float s = k / 4f;
                V far = style == 0 ? new V(218, 119, 106) : style == 1 ? new V(65, 112, 143) : new V(132, 173, 211);
                V near = style == 0 ? new V(31, 32, 66) : style == 1 ? new V(12, 29, 59) : new V(22, 75, 106);
                float mist = .25f * Smooth(silhouette[k], Sea, y);
                var rock = Blend(far, near, .09f + s * .97f - mist);
                if (style == 0) rock += new V(110, 68, 20) * Exp(-Abs(x - Sun) * 10);
                if (style == 1 && k < 2) rock += new V(40, 44, 48) * Smooth(.03f, 0, y - silhouette[k]);
                c = Blend(c, rock, Smooth(0, .0012f, y - silhouette[k]));
            }
            pixels[iy * width + ix] = c;
        }
    }

    static V Water(float x, float y)
    {
        float z = y - Sea;
        float u = (x - .5f) / (.042f + z), v = 1.0f / (.04f + z);
        float wave = Fbm(4 * u, 13 * v, 4);
        float detail = Fbm(11 * u + wave * 2, 38 * v, 4);
        float slope = (wave - .47f) * 1.5f + (detail - .45f) * .7f;
        float xx = x + (.017f + z * .18f) * (detail - .5f);
        float yy = Sea - Max(.001f, z * (1 + 3.6f * slope));
        V mirror = pixels[(int)(Clamp(yy) * height) * width + Math.Min(width - 1, (int)(Clamp(xx) * width))];
        V deep = style == 0 ? new V(23, 32, 61) : style == 1 ? new V(9, 28, 58) : new V(14, 74, 102);
        float reflection = Clamp(.47f + .82f * slope - z * 1.06f);
        V c = Blend(deep, mirror, reflection);
        c += new V(16, 12, 23) * detail;
        float sunline = Exp(-Abs(xx - Sun) / (.005f + .12f * z + .065f * wave));
        float glint = Smooth(.60f, .73f, .58f * wave + .42f * detail + .28f * sunline);
        V sparkle = style == 0 ? new V(255, 164, 62) : new V(156, 224, 252);
        c += sparkle * (sunline * (.38f + glint * 1.3f) + glint * .12f) * Smooth(.41f, .03f, z);
        if (style == 0) c += new V(75, 17, 11) * Exp(-4 * Abs(xx - Sun) - 14 * z);
        return c;
    }

    static void Render(string output)
    {
        pixels = new V[width * height];
        Parallel.For(0, width, Column);
        var data = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                float u = (float)x / width, v = (float)y / height;
                var c = v > Sea ? Water(u, v) : pixels[y * width + x];
                float grain = (Hash(x, y) - .5f) * 5;
                c = V.Clamp(c + new V(grain), V.Zero, new V(255));
                int pos = (y * width + x) * 4;
                data[pos] = (byte)c.Z; data[pos + 1] = (byte)c.Y; data[pos + 2] = (byte)c.X; data[pos + 3] = 255;
            }
        });
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, data, width * 4);
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(output, names[style] + ".jpg"));
        encoder.Save(stream);
        Console.WriteLine(names[style]);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        var output = args.Length > 0 ? args[0] : "windows/Scenes";
        Directory.CreateDirectory(output);
        Icon.Write(Path.Combine(output, "SoundIsle.ico"));
        height = args.Length > 1 ? int.Parse(args[1]) : 1500;
        width = height * 8 / 5;
        for (style = 0; style < 3; style++) Render(output);
    }
}
