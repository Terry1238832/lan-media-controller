using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LanMediaController;
using LanMediaController.Models;
using LanMediaController.Services;
using LanMediaController.UI;

internal static class Program
{
    private static int _checks;

    private static void Check(bool result, string name)
    {
        if (!result) throw new InvalidOperationException(name);
        Console.WriteLine($"PASS {++_checks}  {name}");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Run(args.FirstOrDefault());
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void Run(string? output)
    {
        Check(SyncEngine.IsPeerAddress("192.168.1.12"), "Manual IPv4");
        Check(new[] { "10.1", "42", "0.0.0.0", "224.0.0.1", "::1", "127.0.0.1", "bad" }
            .All(ip => !SyncEngine.IsPeerAddress(ip)), "Reject invalid or unsupported addresses");
        Check(typeof(WindowsNetworkInfo).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
            .SelectMany(m => m.GetCustomAttributes(typeof(System.Runtime.InteropServices.DllImportAttribute), false))
            .Cast<System.Runtime.InteropServices.DllImportAttribute>()
            .All(import => !import.Value.StartsWith("wlanapi", StringComparison.OrdinalIgnoreCase)), "No native WLAN queries");

        // No Start() here. Never open sockets, change login settings, or control a real session.
        var window = new MainWindow();
        var deck = window.Deck;
        var local = new DeviceRecord { DeviceId = "pc", Alias = "书房电脑" };
        var phone = new DeviceRecord { DeviceId = "ios", Alias = "我的 iPhone", Platform = "ios" };
        var mac = new DeviceRecord { DeviceId = "mac", Alias = "MacBook Air", Platform = "macos" };
        var others = new[] { local, phone, mac };
        window.Present(new[] { local }, "Wi-Fi", "192.168.1.28", false);
        Check(!deck.Play.IsEnabled && !deck.Timeline.IsEnabled, "Empty player has no active transport");
        Render(window, 878, 609, output, "idle");

        var track = new PlayerState { SourceId = "music", AppName = "Apple Music", Title = "山间来信",
            Artist = "林间回声", Position = 108, Duration = 263, IsPlaying = true, HasMedia = true };
        local.Player = track;
        local.Sources = new() { new PlayerState { SourceId = "browser", AppName = "Edge", HasMedia = true }, track };
        var copy = local.Snapshot();
        copy.Sources[1].Title = "Other";
        Check(local.Sources[1].Title == "山间来信", "Independent snapshot");
        window.Present(others, "Wi-Fi", "192.168.1.28", false);
        Check(deck.TrackTitle.Text == track.Title && deck.NeedsAnimation, "Select playing source");
        Render(window, 878, 609, output, "listening");
        Render(window, 400, 446, output, "compact");
        Render(window, 420, 800, output, "portrait");
        Render(window, 1100, 455, output, "wide");
        window.SettingsSheet.Visibility = Visibility.Visible;
        window.DeviceNameBox.Text = local.Alias;
        window.ConnectStatus.Text = "例如 192.168.1.12";
        Render(window, 878, 609, output, "settings");
        window.SettingsSheet.Visibility = Visibility.Collapsed;

        var commands = new List<(string action, double seconds, string id)>();
        // Exercise a detached deck to keep tests independent of the real media controller.
        deck = new PlayerDeck();
        deck.Command += (action, pos, id) => commands.Add((action, pos, id));
        deck.UpdatePlayer(local, true);
        deck.Tick(track.UpdatedAt + 2000);
        Check(deck.PositionLabel.Text == "01:50" && commands.Count == 0, "Passive updates do not seek");
        deck.Play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(commands.Single() == ("pause", 0, "music"), "Pause targets the displayed source");
        deck.Timeline.Value = 75;
        Check(commands.Last() == ("seek", 75, "music"), "Keyboard seek targets active source");
        track.Position = 260;
        deck.UpdatePlayer(local, true);
        deck.Forward.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(commands.Last() == ("seek", 263, "music"), "Clamp forward seek");
        track.Position = 5;
        deck.UpdatePlayer(local, true);
        deck.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(commands.Last() == ("seek", 0, "music"), "Clamp backward seek");
        track.IsPlaying = false;
        track.Duration = 0;
        track.Position = 440;
        deck.UpdatePlayer(local, true);
        Check(deck.PositionLabel.Text == "07:20" && !deck.Timeline.IsEnabled && deck.DurationLabel.Text == "--:--",
            "Unknown duration retains elapsed time beyond 5 minutes");
        Check(!deck.NeedsAnimation, "Paused player stops rendering");
        deck.SelectSource("browser");
        Check(deck.AppLabel.Text == "Edge", "Manual source choice");
        deck.UpdatePlayer(phone, true);
        deck.UpdatePlayer(local, true);
        Check(deck.AppLabel.Text == "Edge", "Source choice survives device switching");
        local.Sources.RemoveAt(0);
        deck.UpdatePlayer(local, true);
        Check(deck.AppLabel.Text == "Apple Music", "Missing source falls back to current media");
        track.Title = new string('长', 96);
        track.Artist = new string('名', 96);
        track.AppName = new string('源', 96);
        local.Alias = new string('机', 24);
        window.Present(others, "未连接局域网", "", false);
        Render(window, 400, 446, output, "long-names");
        window.Present(new[] { phone }, "Wi-Fi", "192.168.1.28", false);
        Check(!window.Deck.Play.IsEnabled, "Lost peer falls back to remaining device");
        window.Close();
    }

    private static void Render(MainWindow window, int width, int height, string? output, string name)
    {
        window.Width = width + 16;
        window.Height = height + 39;
        window.Measure(new Size(window.Width, window.Height));
        window.Arrange(new Rect(0, 0, window.Width, window.Height));
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        Console.WriteLine($"{name}: {window.Deck.Turntable.ActualWidth} x {window.Deck.Turntable.ActualHeight}, rail {window.Deck.Timeline.ActualWidth}");
        Check(window.CompactBar.Visibility == (width < 730 ? Visibility.Visible : Visibility.Collapsed)
            && window.Deck.Turntable.ActualHeight > 100 && window.Deck.Timeline.ActualWidth > 120, name + " layout");
        if (output == null) return;
        Directory.CreateDirectory(output);
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (var dc = backdrop.RenderOpen())
            dc.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        image.Render(backdrop);
        image.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(output, name + ".png"));
        png.Save(stream);
    }
}
