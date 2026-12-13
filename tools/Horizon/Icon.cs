using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class Icon
{
    internal static byte[] Png(int size, bool square = false)
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
            var night = new LinearGradientBrush(Color.FromRgb(51, 58, 103), Color.FromRgb(7, 15, 37), 80);
            if (square) dc.DrawRectangle(night, null, new Rect(0, 0, 64, 64));
            else dc.DrawRoundedRectangle(night, null, new Rect(1, 1, 62, 62), 15, 15);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255, 178, 115)), null,
                Geometry.Parse("M15 34 A17 17 0 0 1 49 34 Q41 39 32 34 Q23 29 15 34 Z"));
            dc.DrawGeometry(null, new Pen(Brushes.FloralWhite, 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                Geometry.Parse("M9 41 Q20 35 32 40 T55 39 M15 49 Q23 45 32 49 T49 48"));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(square ? new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0) : bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static void Write(string path)
    {
        int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
        using var output = new BinaryWriter(File.Create(path));
        output.Write((ushort)0);
        output.Write((ushort)1);
        output.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        var layers = new List<byte[]>();
        foreach (int size in sizes)
        {
            var data = Png(size);
            layers.Add(data);
            output.Write((byte)size); output.Write((byte)size); output.Write((ushort)0);
            output.Write((ushort)1); output.Write((ushort)32);
            output.Write(data.Length); output.Write(offset);
            offset += data.Length;
        }
        foreach (var layer in layers) output.Write(layer);
    }
}
