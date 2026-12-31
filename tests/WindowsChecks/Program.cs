using System.IO;
using System.Windows.Threading;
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
            if (args.Contains("--audio")) CheckAudio();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static void CheckAudio()
    {
        using var sound = new Soundscape { Volume = 0 };
        bool failed = false;
        sound.Failed += ex => { failed = true; Console.Error.WriteLine(ex); };
        var loop = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        int stage = 0, ticks = 0;
        timer.Tick += (_, _) =>
        {
            if (failed || ++ticks > 200) loop.Continue = false;
            if (sound.Loading || failed) return;
            if (stage == 0 && sound.Current.Position > .05)
            {
                stage = 1;
                _ = sound.PlayAsync(22);
            }
            else if (stage == 1 && sound.Current.Position > 21)
            {
                sound.Pause();
                stage = 2;
                loop.Continue = false;
            }
        };
        Dispatcher.CurrentDispatcher.InvokeAsync(() => sound.PlayAsync());
        timer.Start();
        Dispatcher.PushFrame(loop);
        timer.Stop();
        Check(!failed && stage == 2 && !sound.Playing, "Muted media backend opened, advanced, sought and paused");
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
        Check(deck.Play.IsEnabled && !deck.Active.IsPlaying && deck.Active.SourceId == Soundscape.Id, "Idle offers local sound, no autoplay");
        Render(window, 878, 609, output, "idle");
        for (int trackIndex = 0; trackIndex < 3; trackIndex++)
        {
            using var samples = new MemoryStream();
            Composer.Write(samples, trackIndex, 12);
            var bytes = samples.GetBuffer();
            var data = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes.AsSpan(44, (int)samples.Length - 44));
            long energy = 0;
            int peak = 0;
            foreach (short sample in data) { energy += (long)sample * sample; peak = Math.Max(peak, Math.Abs((int)sample)); }
            Check(energy / data.Length > 10000 && peak < 32767 && data.Length == 12 * Composer.Rate * 2, $"Stereo soundscape {trackIndex + 1}, finite level, no clipping");
        }

        var track = new PlayerState
        {
            SourceId = "music",
            AppName = "Apple Music",
            Title = "山间来信",
            Artist = "林间回声",
            Position = 108,
            Duration = 263,
            IsPlaying = true,
            HasMedia = true
        };
        local.Player = track;
        local.Sources = new() { new PlayerState { SourceId = "browser", AppName = "Edge", HasMedia = true }, track };
        var copy = local.Snapshot();
        copy.Sources[1].Title = "Other";
        Check(local.Sources[1].Title == "山间来信", "Independent snapshot");
        window.Present(others, "Wi-Fi", "192.168.1.28", false);
        Check(deck.TrackTitle.Text == track.Title && deck.Active.IsPlaying, "Select playing source");
        Render(window, 1060, 686, output, "listening");
        window.ChangeScene(1);
        window.Landscape.Look(-.75);
        window.Landscape.Advance(1.4, true);
        Render(window, 1060, 686, output, "night");
        window.ChangeScene(2);
        Render(window, 1060, 686, output, "day");
        window.ChangeScene(0);
        window.MiniBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(window, 434, 162, output, "mini");
        Check(window.Topmost && window.Deck.Output.Visibility == Visibility.Collapsed, "Pinned mini player");
        window.MiniBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!window.Topmost, "Restore normal player");
        Render(window, 400, 446, output, "compact");
        Render(window, 420, 800, output, "portrait");
        Render(window, 1100, 455, output, "wide");
        window.SettingsSheet.Visibility = Visibility.Visible;
        window.DeviceNameBox.Text = local.Alias;
        window.ConnectStatus.Text = "例如 192.168.1.12";
        Render(window, 878, 609, output, "settings");
        window.Preferences.Visibility = Visibility.Collapsed;
        window.DevicePanel.Visibility = Visibility.Visible;
        window.PanelTitle.Text = "播放设备";
        Render(window, 878, 609, output, "devices");
        window.DevicePanel.Visibility = Visibility.Collapsed;
        window.ScenePanel.Visibility = Visibility.Visible;
        window.BackToMedia.Visibility = Visibility.Collapsed;
        window.PanelTitle.Text = "风景与声景";
        Render(window, 878, 609, output, "scenes");
        window.SettingsSheet.Visibility = Visibility.Collapsed;
        window.ArmAlarm(TimeSpan.FromMinutes(5));
        Check(!string.IsNullOrEmpty(window.Deck.TimerText.Text), "Sleep countdown armed");
        window.Present(new[] { phone }, "Wi-Fi", "192.168.1.28", false);
        Check(string.IsNullOrEmpty(window.Deck.TimerText.Text), "Cancel sleep countdown on device change");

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
        int beforeDrag = commands.Count;
        deck.Sail(.25);
        deck.Sail(.5);
        Check(commands.Count == beforeDrag && deck.PositionLabel.Text == "02:11", "Boat drag previews without sending commands");
        deck.EndSail(true);
        Check(commands.Count == beforeDrag + 1 && commands.Last() == ("seek", 131.5, "music"), "Boat commits one targeted seek");
        deck.Sail(.75);
        deck.UpdatePlayer(phone, true);
        deck.EndSail(true);
        Check(commands.Count == beforeDrag + 1 && !deck.Sailing, "Device change cancels the drag");
        Check(Coast.ProgressAt(-8, 900) == 0 && Coast.ProgressAt(1000, 900) == 1, "Clamp both ends of sailing path");
        deck.UpdatePlayer(local, true);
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
        Check(!deck.Active.IsPlaying, "Paused player");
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
        Check(window.Deck.DeviceLabel.Text == phone.Alias, "Lost peer falls back to remaining device");

        // Phase 1 Control Hub, LeaseManager, anti-CSRF guard & cancellable power checks
        Check(LeaseManager.IsPrivateLanAddress("192.168.1.20") && LeaseManager.IsPrivateLanAddress("10.0.0.5") && LeaseManager.IsPrivateLanAddress("127.0.0.1"),
            "Accept private LAN & loopback addresses");
        Check(!LeaseManager.IsPrivateLanAddress("8.8.8.8") && !LeaseManager.IsPrivateLanAddress("1.1.1.1"),
            "Reject public internet addresses on v2 control API");

        var leases = new LeaseManager();
        var topicEvents = new List<(string topic, bool on)>();
        leases.TopicActivationChanged += (t, on) => topicEvents.Add((t, on));
        leases.Renew("client-a", new[] { "audio" }, ttlMs: 4000, nowMs: 1000);
        Check(leases.HasActiveLease("audio", nowMs: 2000) && !leases.HasActiveLease("display", nowMs: 2000),
            "Lease activates only requested topic");
        leases.Renew("client-a", new[] { "display" }, ttlMs: 4000, nowMs: 2500);
        Check(!leases.HasActiveLease("audio", nowMs: 2600) && leases.HasActiveLease("display", nowMs: 2600),
            "Switching tab immediately drops old topic lease");
        Check(!leases.HasActiveLease("display", nowMs: 7000) && !leases.HasAnyLease(nowMs: 7000),
            "Expired lease auto-recycles to zero active collectors");
        Check(topicEvents.Count >= 4, "Topic activation callbacks fired on lease start and stop");

        using (var testEngine = new SyncEngine())
        {
            var badHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var (stNoHdr, _) = testEngine.HandleV2Request("GET", "/api/lmc/v2/audio", badHeaders, "", "192.168.1.5");
            Check(stNoHdr == 403, "Reject v2 control request without anti-CSRF client header");

            var okHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [LeaseManager.ClientHeaderName] = LeaseManager.ClientHeaderValue
            };
            var (stPublic, _) = testEngine.HandleV2Request("GET", "/api/lmc/v2/audio", okHeaders, "", "8.8.8.8");
            Check(stPublic == 403, "Reject v2 control request from non-private IP");

            var (stLease, _) = testEngine.HandleV2Request("POST", "/api/lmc/v2/lease", okHeaders,
                "{\"clientId\":\"ios-1\",\"topics\":[\"audio\"],\"ttlMs\":5000}", "192.168.1.5");
            Check(stLease == 200 && testEngine.Leases.HasActiveLease("audio"), "Accept valid LAN lease request");
            Check(!testEngine.Processes.IsSamplingActive, "Process sampler stays completely inactive when only audio is leased");

            var (stProcLease, _) = testEngine.HandleV2Request("POST", "/api/lmc/v2/lease", okHeaders,
                "{\"clientId\":\"ios-1\",\"topics\":[\"processes\"],\"ttlMs\":5000}", "192.168.1.5");
            Check(stProcLease == 200 && testEngine.Processes.IsSamplingActive, "Process sampler activates on demand when processes topic is leased");

            var (stProcs, procsJson) = testEngine.HandleV2Request("GET", "/api/lmc/v2/processes?sort=mem&limit=25", okHeaders, "", "192.168.1.5");
            var procSnap = System.Text.Json.JsonSerializer.Deserialize<ProcessSnapshot>(procsJson, ProtocolJson.Options);
            Check(stProcs == 200 && procSnap != null && procSnap.Ok && procSnap.Metrics.MemTotalMb > 0 && procSnap.Processes.Count > 0 && procSnap.Processes.Count <= 25 && procSnap.Apps.Count > 0,
                "Native Win32 process telemetry returns real metrics, top-N processes and whitelisted apps");

            var (stDelta, deltaJson) = testEngine.HandleV2Request("GET", $"/api/lmc/v2/processes?sinceRev={procSnap!.Rev}&sort=mem&limit=25", okHeaders, "", "192.168.1.5");
            var deltaSnap = System.Text.Json.JsonSerializer.Deserialize<ProcessSnapshot>(deltaJson, ProtocolJson.Options);
            Check(stDelta == 200 && deltaSnap != null && deltaSnap.Unchanged && deltaSnap.Processes.Count == 0,
                "Incremental sinceRev short-circuits unchanged process payload");

            // Bodyless DELETE with query parameter (Android HttpURLConnection compatibility)
            var (stDelQ, _) = testEngine.HandleV2Request("DELETE", "/api/lmc/v2/lease?clientId=ios-1", okHeaders, "", "192.168.1.5");
            Check(stDelQ == 200 && !testEngine.Leases.HasAnyLease() && !testEngine.Processes.IsSamplingActive,
                "Bodyless DELETE /api/lmc/v2/lease?clientId=... releases LAN lease and stops process sampler cleanly");
        }

        int killedPid = 0;
        bool killedForce = false;
        string launchedTarget = "";
        using (var procSvc = new WindowsProcessService(
            terminatorOverride: (pid, force) => { killedPid = pid; killedForce = force; return (true, ""); },
            launcherOverride: target => { launchedTarget = target; return (true, ""); }))
        {
            Check(!procSvc.IsSamplingActive && procSvc.SampleCount == 0, "Zero background process sampling before lease");
            procSvc.AllowRemoteProcess = false;
            var deniedKill = procSvc.ExecuteAction(new ProcessActionRequest { Action = "kill", Pid = 99999 }, isRemote: true);
            Check(!deniedKill.Ok && killedPid == 0, "Deny remote process kill when AllowRemoteProcess is off");

            procSvc.AllowRemoteProcess = true;
            var blockedSelf = procSvc.ExecuteAction(new ProcessActionRequest { Action = "kill", Pid = Environment.ProcessId }, isRemote: true);
            Check(!blockedSelf.Ok && killedPid == 0, "Block terminating self process");
            var blockedSys = procSvc.ExecuteAction(new ProcessActionRequest { Action = "kill", Pid = 4 }, isRemote: true);
            Check(!blockedSys.Ok && killedPid == 0, "Block terminating protected System PID 4");
            var blockedCmd = procSvc.ExecuteAction(new ProcessActionRequest { Action = "launch", AppId = "cmd.exe /c whoami" }, isRemote: true);
            Check(!blockedCmd.Ok && string.IsNullOrEmpty(launchedTarget), "Reject unwhitelisted remote launch command");

            var okLaunch = procSvc.ExecuteAction(new ProcessActionRequest { Action = "launch", AppId = "notepad" }, isRemote: true);
            Check(okLaunch.Ok && launchedTarget == "notepad.exe", "Allow launching host-whitelisted app by ID");
            var okKill = procSvc.ExecuteAction(new ProcessActionRequest { Action = "kill", Pid = 99999 }, isRemote: true);
            Check(okKill.Ok && killedPid == 99999 && killedForce, "Execute guarded kill on non-protected PID");
        }

        string executedPower = "";
        using (var powerSvc = new WindowsDisplayPowerService(act => executedPower = act))
        {
            powerSvc.AllowRemotePower = false;
            var denied = powerSvc.ExecuteAction(new DisplayPowerActionRequest { Action = "shutdown", DelaySec = 5 }, isRemote: true);
            Check(!denied.Ok && string.IsNullOrEmpty(denied.PendingPowerAction), "Deny remote shutdown when AllowRemotePower is off");

            powerSvc.AllowRemotePower = true;
            var armed = powerSvc.ExecuteAction(new DisplayPowerActionRequest { Action = "restart", DelaySec = 5 }, isRemote: true);
            Check(armed.Ok && armed.PendingPowerAction == "restart" && armed.PendingPowerRemainingSec >= 4, "Arm 5s cancellable restart countdown");
            var cancelled = powerSvc.ExecuteAction(new DisplayPowerActionRequest { Action = "cancelPower" }, isRemote: true);
            Check(cancelled.Ok && string.IsNullOrEmpty(cancelled.PendingPowerAction) && string.IsNullOrEmpty(executedPower),
                "Cancel pending power action before execution");

            var awakeOn = powerSvc.ExecuteAction(new DisplayPowerActionRequest { Action = "setKeepAwake", Enabled = true }, isRemote: false);
            var awakeOff = powerSvc.ExecuteAction(new DisplayPowerActionRequest { Action = "setKeepAwake", Enabled = false }, isRemote: false);
            Check(awakeOn.KeepAwake && !awakeOff.KeepAwake, "Toggle process-scoped Win32 keep-awake request cleanly");
        }

        // Phase 3 Productivity Hub tests: anti-loop clipboard, 64KB streaming file + SHA-256 + traversal guard, http-only URL & action whitelist
        var tempRecvDir = Path.Combine(Path.GetTempPath(), "SoundIsleTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            string mockClip = "";
            int broadcasts = 0;
            string lastOpenedUrl = "";
            string lastQuickAction = "";
            using var tools = new WindowsToolsService(
                receiveDirOverride: tempRecvDir,
                clipboardReaderOverride: () => mockClip,
                clipboardWriterOverride: txt => mockClip = txt,
                urlOpenerOverride: u => lastOpenedUrl = u,
                actionRunnerOverride: id => { lastQuickAction = id; return (true, "ok:" + id); });
            tools.LocalClipboardChanged += (_, _) => broadcasts++;

            // Auto push ignored while AutoClipboardSync is off; manual push applies
            tools.ApplyRemoteClipboard(new ClipboardPushRequest { Text = "ignored-auto", Auto = true });
            Check(mockClip == "", "Ignore background auto-clipboard push while auto-sync is off");

            tools.SetAutoClipboardSync(true);
            tools.ApplyRemoteClipboard(new ClipboardPushRequest { Text = "from-mac-999", Auto = true, SourceAlias = "Mac" });
            Check(mockClip == "from-mac-999", "Apply incoming remote clipboard text");
            Check(!tools.NotifyIfLocalClipboardChanged() && broadcasts == 0, "Suppress SHA-256 echo loop after remote clipboard apply");

            mockClip = "fresh-win-copy";
            Check(tools.NotifyIfLocalClipboardChanged() && broadcasts == 1, "Emit broadcast once on genuinely new local copy");
            Check(!tools.NotifyIfLocalClipboardChanged() && broadcasts == 1, "Deduplicate repeated identical local clipboard check");

            // Streaming 200 KB multi-chunk file transfer with path-traversal filename & SHA-256 check
            var payload = new byte[200 * 1024];
            new Random(42).NextBytes(payload);
            var validSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
            using (var ms = new MemoryStream(payload, 1024, payload.Length - 1024))
            {
                var recvOk = tools.ReceiveFileStreamAsync(ms, payload, 0, 1024, "../../evil/..\\sample.bin", payload.Length, validSha, "iPhone", CancellationToken.None).GetAwaiter().GetResult();
                Check(recvOk.Ok && recvOk.SizeBytes == payload.Length && Path.GetDirectoryName(recvOk.SavedPath) == tempRecvDir && Path.GetFileName(recvOk.SavedPath) == "sample.bin",
                    "Stream multi-chunk file directly to disk with path-traversal sanitization and SHA-256 pass");
                Check(File.ReadAllBytes(recvOk.SavedPath).SequenceEqual(payload), "Streamed file matches original bytes exactly");
            }
            using (var msBad = new MemoryStream(payload))
            {
                var recvBad = tools.ReceiveFileStreamAsync(msBad, Array.Empty<byte>(), 0, 0, "corrupt.bin", payload.Length, new string('0', 64), "iPhone", CancellationToken.None).GetAwaiter().GetResult();
                Check(!recvBad.Ok && Directory.GetFiles(tempRecvDir, "*.part").Length == 0,
                    "Reject mismatched SHA-256 file stream and clean up temporary .part file");
            }

            // Strict URL & Quick Action whitelists
            Check(!tools.OpenUrl("file:///C:/Windows/win.ini").Ok && string.IsNullOrEmpty(lastOpenedUrl), "Reject non-HTTP file:// URL");
            Check(!tools.OpenUrl("javascript:alert(1)").Ok && string.IsNullOrEmpty(lastOpenedUrl), "Reject javascript: URL");
            Check(tools.OpenUrl("https://github.com/Terry1238832").Ok && lastOpenedUrl == "https://github.com/Terry1238832", "Allow valid https:// URL");
            Check(!tools.RunQuickAction("cmd /c dir").Ok && string.IsNullOrEmpty(lastQuickAction), "Reject unwhitelisted remote quick action");
            Check(tools.RunQuickAction("open_downloads").Ok && lastQuickAction == "open_downloads", "Run host-whitelisted quick action");
        }
        finally
        {
            try { if (Directory.Exists(tempRecvDir)) Directory.Delete(tempRecvDir, recursive: true); } catch { }
        }

        // Phase 4 Remote Desktop binary protocol, dirty-frame throttling, input injection & 3.5s ACK circuit breaker tests
        {
            var mBytes = ScreenStreamProtocol.EncodeMousePayload(ScreenStreamProtocol.MouseWheel, 0.25, 0.75, wheelDelta: -3, wheelHDelta: 1, displayIndex: 2);
            Check(ScreenStreamProtocol.TryDecodeMousePayload(mBytes, out var mt, out var mx, out var my, out var wd, out var whd, out var di)
                && mt == ScreenStreamProtocol.MouseWheel && Math.Abs(mx - 0.25) < 0.001 && Math.Abs(my - 0.75) < 0.001 && wd == -3 && whd == 1 && di == 2,
                "Binary mouse frame encodes and decodes normalized coordinates accurately");

            var kBytes = ScreenStreamProtocol.EncodeKeyPayload(ScreenStreamProtocol.KeyTap, ScreenStreamProtocol.ModCtrl, ScreenStreamProtocol.KeyCopy);
            Check(ScreenStreamProtocol.TryDecodeKeyPayload(kBytes, out var kt, out var km, out var kc)
                && kt == ScreenStreamProtocol.KeyTap && km == ScreenStreamProtocol.ModCtrl && kc == ScreenStreamProtocol.KeyCopy,
                "Binary key frame encodes and decodes modifiers and canonical key accurately");

            var vBytes = ScreenStreamProtocol.EncodeVideoPayload(1280, 720, 1, 2, 24, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
            Check(ScreenStreamProtocol.TryDecodeVideoMeta(vBytes, out var vw, out var vh, out var vdi, out var vdc, out var vfps)
                && vw == 1280 && vh == 720 && vdi == 1 && vdc == 2 && vfps == 24,
                "Binary video frame header encodes and decodes metadata accurately");

            // Full TCP loopback test with mock capturer & input callbacks
            byte gotMouseType = 255;
            ushort gotKey = 0;
            string gotText = "";
            ulong fakeHash = 11111UL;
            var fakeJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0xFF, 0xD9 };

            using var screenHost = new WindowsScreenStreamHost(
                captureOverride: (_, _, _) => (640, 360, fakeJpeg, fakeHash),
                mouseOverride: (t, _, _, _) => gotMouseType = t,
                keyOverride: (_, _, k) => gotKey = k,
                textOverride: s => gotText = s,
                ackTimeoutMs: 650,
                hostKeepAliveMs: 300);
            screenHost.Start(53340);
            Check(!screenHost.IsStreaming && screenHost.FramesSentTotal == 0, "Zero screen streaming before viewer connects");

            // Verify exclusive TCP port binding forces a second host onto the next free port
            using (var secondHost = new WindowsScreenStreamHost(captureOverride: (_, _, _) => (640, 360, fakeJpeg, 1UL)))
            {
                secondHost.Start(screenHost.ActualPort);
                Check(secondHost.ActualPort == screenHost.ActualPort + 1, "Exclusive TCP bind prevents silent port hijacking on Windows");
            }

            // Verify AllowRemoteScreen=false denies viewer cleanly
            screenHost.AllowRemoteScreen = false;
            using (var deniedClient = new ScreenStreamClient())
            {
                ScreenHostStatus? deniedStatus = null;
                var deniedEv = new ManualResetEventSlim(false);
                deniedClient.StatusReceived += st => { deniedStatus = st; deniedEv.Set(); };
                deniedClient.ConnectAsync("127.0.0.1", screenHost.ActualPort, new ScreenHelloConfig()).GetAwaiter().GetResult();
                deniedEv.Wait(2000);
                Check(deniedStatus != null && !deniedStatus.Ok && !screenHost.IsStreaming, "Deny remote screen stream when AllowRemoteScreen is off");
            }

            // Enable remote screen, verify frames, static dirty-frame suppression, host keepalive ping, instant wake-on-input, and mouse/key/Unicode input
            screenHost.AllowRemoteScreen = true;
            using (var client = new ScreenStreamClient())
            {
                int receivedFrames = 0;
                int gotW = 0, gotH = 0;
                var frameEv = new ManualResetEventSlim(false);
                client.FrameReceived += (_, w, h, _, _) => { gotW = w; gotH = h; Interlocked.Increment(ref receivedFrames); frameEv.Set(); };
                bool connected = client.ConnectAsync("127.0.0.1", screenHost.ActualPort, new ScreenHelloConfig { MaxWidth = 960, MaxFps = 20 }).GetAwaiter().GetResult();
                Check(connected && frameEv.Wait(2500) && receivedFrames >= 1 && gotW == 640 && gotH == 360,
                    "Loopback TCP remote desktop stream connects and delivers video frames");

                // Keep static hash unchanged -> dirty-frame throttle skips encodes AND host emits 12-byte liveness keepalive pings
                Thread.Sleep(550);
                Check(screenHost.FramesSkippedStatic > 0 && screenHost.KeepAlivesSentTotal >= 1 && client.HostKeepAlivesReceived >= 1,
                    "Static desktop skips video encodes while sending 12-byte host keepalive pings to keep mobile clients alive");

                // Verify instant wake-on-input: mutate hash and click -> frame must wake and arrive well under 300ms (not waiting 800ms backoff!)
                frameEv.Reset();
                fakeHash = 22222UL;
                var wakeSw = System.Diagnostics.Stopwatch.StartNew();
                client.SendMouseAsync(ScreenStreamProtocol.MouseLeftDown, 0.5, 0.5).GetAwaiter().GetResult();
                bool wokeFast = frameEv.Wait(350);
                wakeSw.Stop();
                Check(wokeFast && wakeSw.ElapsedMilliseconds < 350, $"Input immediately wakes static screen backoff ({wakeSw.ElapsedMilliseconds}ms)");

                client.SendKeyAsync(ScreenStreamProtocol.KeyTap, 0, ScreenStreamProtocol.KeyCopy).GetAwaiter().GetResult();
                client.SendTextAsync("声屿5.0").GetAwaiter().GetResult();
                for (int i = 0; i < 20 && (gotMouseType == 255 || gotKey == 0 || gotText != "声屿5.0"); i++) Thread.Sleep(30);
                Check(gotMouseType == ScreenStreamProtocol.MouseLeftDown && gotKey == ScreenStreamProtocol.KeyCopy && gotText == "声屿5.0",
                    "Remote desktop forwards mouse, semantic shortcut key, and Unicode Chinese text cleanly");

                client.Disconnect(silent: true);
                for (int i = 0; i < 30 && screenHost.IsStreaming; i++) Thread.Sleep(40);
                Check(!screenHost.IsStreaming, "Disconnecting viewer tears down capture host cleanly");
            }

            // Verify extended punctuation & numpad WPF key mapping
            Check(ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.OemMinus) == ScreenStreamProtocol.KeyMinus
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.OemComma) == ScreenStreamProtocol.KeyComma
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.OemPeriod) == ScreenStreamProtocol.KeyPeriod
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.OemQuestion) == ScreenStreamProtocol.KeySlash
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.OemSemicolon) == ScreenStreamProtocol.KeySemicolon
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.Insert) == ScreenStreamProtocol.KeyInsert
                && ControlHubOverlay.MapWpfKeyToCanonical(System.Windows.Input.Key.NumPad7) == '7',
                "WPF keyboard mapper covers punctuation, Insert, and NumPad keys");

            // Verify ACK circuit breaker kills stalled connection automatically
            using (var rawTcp = new System.Net.Sockets.TcpClient())
            {
                rawTcp.Connect("127.0.0.1", screenHost.ActualPort);
                var helloBytes = ScreenStreamProtocol.EncodeFrame(ScreenStreamProtocol.TypeHelloConfig, 0, 1,
                    ScreenStreamProtocol.EncodeJson(new ScreenHelloConfig { MaxWidth = 960, MaxFps = 15 }));
                rawTcp.GetStream().Write(helloBytes, 0, helloBytes.Length);
                for (int i = 0; i < 25 && !screenHost.IsStreaming; i++) Thread.Sleep(30);
                Check(screenHost.IsStreaming, "Raw client activates streaming session");
                // Send zero KeepAlive ACKs -> host 650ms circuit breaker must tear down session automatically!
                for (int i = 0; i < 40 && screenHost.IsStreaming; i++) Thread.Sleep(50);
                Check(!screenHost.IsStreaming, "ACK circuit breaker automatically terminates stalled stream without KeepAlive");
            }
        }

        window.OpenControlHubFor("pc");
        Check(window.HubHost.Visibility == Visibility.Visible, "Open Control Hub overlay cleanly");
        var hub = window.ControlHub!;

        // Verify zero-flicker in-place updates on Audio & Display tabs (repeated polls must NOT rebuild DOM)
        var sampleAudio = new AudioSnapshot
        {
            Ok = true, Supported = true, MasterVolume = 0.4, MasterMuted = false,
            Devices = new() { new AudioDeviceInfo { Id = "d1", Name = "Speakers", IsDefault = true } },
            Sessions = new() { new AudioSessionInfo { Id = "app:chrome", Name = "Chrome", Volume = 0.7, Active = true } }
        };
        hub.RenderAudioTab(sampleAudio);
        int audioBuilds1 = hub.AudioRebuildCount;
        sampleAudio.MasterVolume = 0.65;
        sampleAudio.Sessions[0].Volume = 0.35;
        hub.RenderAudioTab(sampleAudio);
        Check(hub.AudioRebuildCount == audioBuilds1, "Audio tab updates volumes in place without tearing down controls");

        var sampleDisp = new DisplayPowerSnapshot
        {
            Ok = true, Supported = true, PendingPowerAction = "restart", PendingPowerRemainingSec = 5,
            Displays = new() { new DisplayInfo { Id = "wmi-internal", Name = "内置屏", Brightness = 0.8, SupportsBrightness = true, IsPrimary = true } }
        };
        hub.RenderDisplayTab(sampleDisp);
        int dispBuilds1 = hub.DisplayRebuildCount;
        sampleDisp.PendingPowerRemainingSec = 4;
        sampleDisp.Displays[0].Brightness = 0.5;
        hub.RenderDisplayTab(sampleDisp);
        Check(hub.DisplayRebuildCount == dispBuilds1, "Display tab updates brightness and countdown in place without tearing down controls");

        Render(window, 1060, 686, output, "control-hub");
        window.OpenControlHubFor("pc", "processes");
        hub.RenderProcessesTab(new ProcessSnapshot
        {
            Ok = true, Supported = true, Rev = 1,
            Metrics = new SystemMetrics { CpuPct = 18.5, MemUsedMb = 8192, MemTotalMb = 16384, ProcessCount = 120 },
            Processes = new() { new ProcessItem { Pid = 1001, Name = "Chrome", CpuPct = 6.2, MemMb = 420, Threads = 24, HasWindow = true, CanFocus = true } },
            Apps = new() { new LaunchableApp { Id = "notepad", Name = "记事本", Subtitle = "快速记录" } }
        });
        Render(window, 1060, 686, output, "control-hub-processes");
        Render(window, 460, 686, output, "control-hub-processes-narrow");
        Check(hub.SearchInputBox != null && hub.SearchInputBox.Background == Brushes.Transparent,
            "Process search TextBox uses transparent template so placeholder remains visible");
        window.OpenControlHubFor("pc", "tools");
        hub.RenderToolsTab(new ToolsSnapshot
        {
            Ok = true, Supported = true, ClipboardPreview = "Hello Sound Isle",
            ReceiveDir = @"C:\Users\Test\Downloads\SoundIsle",
            Actions = new() { new QuickActionItem { Id = "open_downloads", Name = "打开接收文件夹", Subtitle = "查看文件" } }
        });
        Render(window, 1060, 686, output, "control-hub-tools");
        Check(hub.ToolsClipInputBox != null && hub.ToolsUrlInputBox != null
            && hub.ToolsClipInputBox.Background == Brushes.Transparent
            && hub.ToolsUrlInputBox.Background == Brushes.Transparent
            && hub.ToolsClipInputBox.Template != null,
            "Tools TextBoxes use transparent template so placeholder hints remain visible");
        window.OpenControlHubFor("pc", "screen");
        Render(window, 1060, 686, output, "control-hub-screen");
        Check(hub.ScreenTextInputBox != null && hub.ScreenTextInputBox.Background == Brushes.Transparent,
            "Remote Desktop text box uses transparent template so placeholder remains visible");
        hub.ForceRemoteCaptureForTest = true;
        Check(hub.IsCapturingRemoteInput, "Remote Desktop canvas signals active remote input capture to prevent Esc closing Hub");
        hub.ForceRemoteCaptureForTest = false;
        window.Close();
    }

    private static void Render(MainWindow window, int width, int height, string? output, string name)
    {
        window.Width = width;
        window.Height = height;
        window.Measure(new Size(window.Width, window.Height));
        window.Arrange(new Rect(0, 0, window.Width, window.Height));
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        Console.WriteLine($"{name}: {window.Landscape.ActualWidth} x {window.Landscape.ActualHeight}, rail {window.Deck.Timeline.ActualWidth}");
        Check(window.Deck.DeviceLabel.Visibility == (width < 735 ? Visibility.Collapsed : Visibility.Visible)
            && window.Landscape.ActualHeight > 100 && window.Deck.Timeline.ActualWidth > 120, name + " layout");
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
