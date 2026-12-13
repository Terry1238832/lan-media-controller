using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using LanMediaController.Services;
using LanMediaController.UI;
using static System.Math;

// Run from the project root. Pass the path to ffmpeg to regenerate the AAC loops too.
internal static class Program
{
    const string Assets = "shared/Isle/";
    const double Tilt = .147;

    [STAThread]
    static void Main(string[] args)
    {
        if (!Directory.Exists("windows/Scenes")) throw new InvalidOperationException("Run from repository root.");
        Directory.CreateDirectory(Assets);
        string[] skies = ["Amber", "Polar", "Blue"];
        for (int i = 0; i < skies.Length; i++)
        {
            Render(skies[i], new IslandModel(i).Build(), 800, 480, 400, 2);
            if (args.Length != 0)
            {
                var info = new System.Diagnostics.ProcessStartInfo(args[0]) { RedirectStandardInput = true };
                foreach (string part in new[] { "-loglevel", "error", "-y", "-i", "pipe:0", "-c:a", "aac", "-b:a", "96k", Assets + skies[i] + ".m4a" })
                    info.ArgumentList.Add(part);
                using var encoder = System.Diagnostics.Process.Start(info)!;
                using (var input = encoder.StandardInput.BaseStream) Composer.Write(input, i, Soundscape.Seconds);
                encoder.WaitForExit();
                if (encoder.ExitCode != 0) throw new IOException("AAC encoding failed.");
            }
        }
        Render("Sail", new IslandModel(0).Sailboat(), 96, 96, 86, 4);
        File.WriteAllBytes("ios/LanMediaController/Assets.xcassets/AppIcon.appiconset/icon-1024.png", Icon.Png(1024, true));
        Icon.Write("assets/app.ico");
        foreach (int size in new[] { 64, 192, 512, 1024 })
            File.WriteAllBytes($"assets/icon-{size}.png", Icon.Png(size));
        const string res = "android/app/src/main/res/mipmap-";
        File.WriteAllBytes(res + "xxhdpi/ic_launcher.png", Icon.Png(144));
        File.WriteAllBytes(res + "xxxhdpi/ic_launcher.png", Icon.Png(192));
        using var icon = new MemoryStream();
        void Chunk(string id, int size) {
            icon.Write(Encoding.ASCII.GetBytes(id));
            byte[] value = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(value, size);
            icon.Write(value);
        }
        icon.Position = 8;
        foreach (var (id, size) in new[] { ("icp4",16), ("icp5",32), ("icp6",64), ("ic07",128), ("ic08",256), ("ic09",512), ("ic10",1024) })
        {
            var data = Icon.Png(size);
            Chunk(id, data.Length + 8);
            icon.Write(data);
        }
        icon.Position = 0;
        Chunk("icns", (int)icon.Length);
        File.WriteAllBytes("assets/AppIcon.icns", icon.ToArray());
    }

    static void Render(string name, Model3D model, int w, int h, int waterline, int density)
    {
        var viewport = new Viewport3D {
            Camera = new OrthographicCamera(new(0, 1600 * Sin(Tilt), 1600 * Cos(Tilt)),
                new(0, -Sin(Tilt), -Cos(Tilt)), new(0, Cos(Tilt), -Sin(Tilt)), w) {
                    NearPlaneDistance = 10, FarPlaneDistance = 5000
                }
        };
        viewport.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
        viewport.Children.Add(new ModelVisual3D {
            Content = model, Transform = new TranslateTransform3D(0, (h * .5 - waterline) / Cos(Tilt), 0)
        });
        var size = new Size(w * density, h * density);
        viewport.Measure(size);
        viewport.Arrange(new Rect(size));
        viewport.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(viewport);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Assets + name + ".png");
        encoder.Save(output);
    }
}
