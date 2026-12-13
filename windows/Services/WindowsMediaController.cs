using System.Diagnostics;
using System.Runtime.InteropServices;
using LanMediaController.Models;
using Windows.Media.Control;

namespace LanMediaController.Services;

public sealed class WindowsMediaController : IDisposable
{
    private const byte VkMediaNextTrack = 0xB0;
    private const byte VkMediaPrevTrack = 0xB1;
    private const byte VkMediaPlayPause = 0xB3;
    private const uint KeyEventFKeyUp = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly List<GlobalSystemMediaTransportControlsSession> _attachedSessions = new();
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _sessionsById = new();
    private readonly object _sessionsLock = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private System.Threading.Timer? _reconcileTimer;
    private bool _disposed;
    private string? _fallbackSourceId;

    public event Action<PlayerState, List<PlayerState>>? StateChanged;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager != null)
            {
                _manager.CurrentSessionChanged += OnSessionsChanged;
                _manager.SessionsChanged += OnSessionsChanged;
            }
        }
        catch
        {
            // Continue with periodic fallback detection even if WinRT SMTC fails to initialize
        }

        await RefreshNowAsync();

        _reconcileTimer = new System.Threading.Timer(
            _ => _ = RefreshNowAsync(),
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(2));
    }

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        _ = RefreshNowAsync();
    }

    private void OnSessionPropertyChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshNowAsync();
    }

    private static bool SameSession(
        GlobalSystemMediaTransportControlsSession a,
        GlobalSystemMediaTransportControlsSession b) => ReferenceEquals(a, b) || Equals(a, b);

    private void SyncAttachedSessions(IReadOnlyList<GlobalSystemMediaTransportControlsSession> currentSessions)
    {
        foreach (var old in _attachedSessions)
        {
            if (!currentSessions.Any(s => SameSession(s, old)))
            {
                try
                {
                    old.MediaPropertiesChanged -= OnSessionPropertyChanged;
                    old.PlaybackInfoChanged -= OnSessionPropertyChanged;
                    old.TimelinePropertiesChanged -= OnSessionPropertyChanged;
                }
                catch { }
            }
        }
        _attachedSessions.RemoveAll(old => !currentSessions.Any(s => SameSession(s, old)));

        foreach (var s in currentSessions)
        {
            if (!_attachedSessions.Any(existing => SameSession(existing, s)))
            {
                try
                {
                    s.MediaPropertiesChanged += OnSessionPropertyChanged;
                    s.PlaybackInfoChanged += OnSessionPropertyChanged;
                    s.TimelinePropertiesChanged += OnSessionPropertyChanged;
                    _attachedSessions.Add(s);
                }
                catch { }
            }
        }
    }

    private async Task<PlayerState?> ReadSessionStateAsync(GlobalSystemMediaTransportControlsSession session, string sourceId)
    {
        try
        {
            var appName = FriendlyAppName(session.SourceAppUserModelId ?? "");
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            string title = "";
            string artist = "";
            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (props != null)
                {
                    title = (props.Title ?? "").Trim();
                    artist = (props.Artist ?? "").Trim();
                }
            }
            catch { }

            double duration = 0;
            double position = 0;
            long updatedAt = ProtocolJson.NowMillis();

            if (timeline != null)
            {
                duration = Math.Max(0, (timeline.EndTime - timeline.StartTime).TotalSeconds);
                position = Math.Max(0, (timeline.Position - timeline.StartTime).TotalSeconds);
                if (timeline.LastUpdatedTime != DateTimeOffset.MinValue)
                {
                    var lastUpMs = timeline.LastUpdatedTime.ToUnixTimeMilliseconds();
                    if (lastUpMs > 1_600_000_000_000L && lastUpMs <= updatedAt + 5000)
                    {
                        if (isPlaying)
                        {
                            var delta = Math.Max(0, (updatedAt - lastUpMs) / 1000.0);
                            position = duration > 0 ? Math.Min(duration, position + delta) : (position + delta);
                        }
                    }
                }
            }

            bool hasMedia = !string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(appName) || duration > 0 || isPlaying;
            return new PlayerState
            {
                SourceId = sourceId,
                AppName = appName,
                Title = title,
                Artist = artist,
                IsPlaying = isPlaying,
                Position = position,
                Duration = duration,
                HasMedia = hasMedia,
                UpdatedAt = updatedAt
            };
        }
        catch
        {
            return null;
        }
    }

    public async Task RefreshNowAsync()
    {
        if (_disposed) return;
        if (!await _refreshLock.WaitAsync(0)) return;
        try
        {
            if (_manager != null)
            {
                IReadOnlyList<GlobalSystemMediaTransportControlsSession>? rawSessions = null;
                GlobalSystemMediaTransportControlsSession? currentSys = null;
                try { rawSessions = _manager.GetSessions(); } catch { }
                try { currentSys = _manager.GetCurrentSession(); } catch { }

                var sessionList = new List<GlobalSystemMediaTransportControlsSession>();
                if (rawSessions != null)
                {
                    foreach (var s in rawSessions)
                    {
                        if (!sessionList.Any(existing => SameSession(existing, s)))
                            sessionList.Add(s);
                    }
                }
                // GetSessions() already contains the current system session; CsWinRT may return a fresh
                // wrapper/proxy from GetCurrentSession(), so only fall back to it when GetSessions() is empty.
                if (sessionList.Count == 0 && currentSys != null)
                {
                    sessionList.Add(currentSys);
                }

                SyncAttachedSessions(sessionList);

                var nextMap = new Dictionary<string, GlobalSystemMediaTransportControlsSession>(StringComparer.OrdinalIgnoreCase);
                var states = new List<PlayerState>();
                var countsByBase = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                string? currentSysSourceId = null;
                string currentSysBaseKey = (currentSys?.SourceAppUserModelId ?? "").Trim().ToLowerInvariant();
                string? currentSysBaseFallbackId = null;

                foreach (var s in sessionList)
                {
                    var rawAumid = (s.SourceAppUserModelId ?? "unknown").Trim();
                    var baseKey = rawAumid.ToLowerInvariant();
                    countsByBase.TryGetValue(baseKey, out int idx);
                    idx++;
                    countsByBase[baseKey] = idx;
                    var sourceId = idx == 1 ? baseKey : $"{baseKey}#{idx}";

                    var st = await ReadSessionStateAsync(s, sourceId);
                    if (st == null) continue;
                    if (idx > 1 && !string.IsNullOrEmpty(st.AppName))
                        st.AppName = $"{st.AppName} ({idx})";

                    nextMap[sourceId] = s;
                    states.Add(st);
                    if (currentSys != null && SameSession(s, currentSys))
                        currentSysSourceId = sourceId;
                    else if (currentSysBaseFallbackId == null && !string.IsNullOrEmpty(currentSysBaseKey) && baseKey == currentSysBaseKey)
                        currentSysBaseFallbackId = sourceId;
                }
                currentSysSourceId ??= currentSysBaseFallbackId;

                // Filter out completely blank ghost sessions if real media sessions exist
                var meaningful = states.Where(st => !string.IsNullOrEmpty(st.Title) || st.IsPlaying || st.Duration > 0).ToList();
                if (meaningful.Count > 0)
                    states = meaningful;

                // Keep pill order STABLE alphabetically by AppName then SourceId so pills never jump when toggling play/pause
                states = states
                    .OrderBy(st => st.AppName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(st => st.SourceId, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                lock (_sessionsLock)
                {
                    _sessionsById.Clear();
                    _fallbackSourceId = null;
                    foreach (var kv in nextMap)
                        _sessionsById[kv.Key] = kv.Value;
                }

                if (states.Count > 0)
                {
                    var primary = states.FirstOrDefault(st => st.IsPlaying)
                        ?? (currentSysSourceId != null ? states.FirstOrDefault(st => st.SourceId == currentSysSourceId) : null)
                        ?? states[0];

                    StateChanged?.Invoke(primary.Clone(), states.Select(st => st.Clone()).ToList());
                    return;
                }
            }

            // Fallback: inspect running music player windows if SMTC has no session
            var fallback = TryDetectPlayerProcessWindow();
            lock (_sessionsLock) _fallbackSourceId = fallback.HasMedia ? fallback.SourceId : null;
            var fallbackList = fallback.HasMedia ? new List<PlayerState> { fallback.Clone() } : new List<PlayerState>();
            StateChanged?.Invoke(fallback, fallbackList);
        }
        catch { }
        finally
        {
            _refreshLock.Release();
        }
    }

    private GlobalSystemMediaTransportControlsSession? ResolveTargetSession(string? sourceId)
    {
        lock (_sessionsLock)
        {
            // Never redirect a command for a vanished source to another player.
            if (!string.IsNullOrWhiteSpace(sourceId))
                return _sessionsById.GetValueOrDefault(sourceId.Trim());
        }

        if (_manager == null) return null;
        try
        {
            var sessions = _manager.GetSessions();
            if (sessions != null)
            {
                foreach (var s in sessions)
                {
                    try
                    {
                        if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                            return s;
                    }
                    catch { }
                }
            }
            return _manager.GetCurrentSession() ?? sessions?.FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public async Task ExecuteCommandAsync(string action, double positionSeconds = 0, string? sourceId = null)
    {
        var session = ResolveTargetSession(sourceId);
        bool handled = false;

        if (session != null)
        {
            try
            {
                switch (action)
                {
                    case "play":
                        handled = await session.TryPlayAsync();
                        break;
                    case "pause":
                        handled = await session.TryPauseAsync();
                        break;
                    case "toggle":
                        handled = await session.TryTogglePlayPauseAsync();
                        break;
                    case "prev":
                        handled = await session.TrySkipPreviousAsync();
                        break;
                    case "next":
                        handled = await session.TrySkipNextAsync();
                        break;
                    case "seek":
                        var timeline = session.GetTimelineProperties();
                        var startOffset = timeline?.StartTime ?? TimeSpan.Zero;
                        var targetTicks = (startOffset + TimeSpan.FromSeconds(Math.Max(0, positionSeconds))).Ticks;
                        handled = await session.TryChangePlaybackPositionAsync(targetTicks);
                        if (handled) await session.TryPlayAsync();
                        break;
                }
            }
            catch
            {
                handled = false;
            }
        }

        if (!handled)
        {
            // Global keys act on whatever owns system focus. Only use them for
            // untargeted controls or when we are displaying a process fallback.
            bool fallback;
            lock (_sessionsLock)
                fallback = string.IsNullOrWhiteSpace(sourceId) || (_sessionsById.Count == 0 &&
                    !string.IsNullOrEmpty(_fallbackSourceId) &&
                    string.Equals(sourceId, _fallbackSourceId, StringComparison.OrdinalIgnoreCase));
            if (fallback) SendFallbackMediaKey(action);
        }

        await Task.Delay(220);
        await RefreshNowAsync();
    }

    private static void SendFallbackMediaKey(string action)
    {
        byte vk = action switch
        {
            "play" or "pause" or "toggle" => VkMediaPlayPause,
            "next" => VkMediaNextTrack,
            "prev" => VkMediaPrevTrack,
            _ => 0
        };
        if (vk == 0) return;
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, KeyEventFKeyUp, UIntPtr.Zero);
    }

    private static PlayerState TryDetectPlayerProcessWindow()
    {
        var candidates = new (string procName, string label)[]
        {
            ("QQMusic", "QQ音乐"),
            ("cloudmusic", "网易云音乐"),
            ("Spotify", "Spotify"),
            ("KuGou", "酷狗音乐"),
            ("kwmusic", "酷我音乐"),
            ("PotPlayerMini64", "PotPlayer"),
            ("vlc", "VLC")
        };

        foreach (var (procName, label) in candidates)
        {
            try
            {
                var procs = Process.GetProcessesByName(procName);
                foreach (var p in procs)
                {
                    var winTitle = (p.MainWindowTitle ?? "").Trim();
                    if (!string.IsNullOrEmpty(winTitle))
                    {
                        var cleanTitle = winTitle.Equals(label, StringComparison.OrdinalIgnoreCase)
                                      || winTitle.Equals(procName, StringComparison.OrdinalIgnoreCase)
                            ? ""
                            : winTitle;
                        return new PlayerState
                        {
                            SourceId = procName.ToLowerInvariant(),
                            AppName = label,
                            Title = cleanTitle,
                            Artist = "",
                            IsPlaying = false,
                            Position = 0,
                            Duration = 0,
                            HasMedia = true,
                            UpdatedAt = ProtocolJson.NowMillis()
                        };
                    }
                }
            }
            catch { }
        }

        return new PlayerState { HasMedia = false, UpdatedAt = ProtocolJson.NowMillis() };
    }

    private static string FriendlyAppName(string aumid)
    {
        var lower = aumid.ToLowerInvariant();
        if (lower.Contains("qqmusic")) return "QQ音乐";
        if (lower.Contains("cloudmusic") || lower.Contains("netease")) return "网易云音乐";
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("applemusic") || lower.Contains("itunes")) return "Apple Music";
        if (lower.Contains("kugou")) return "酷狗音乐";
        if (lower.Contains("kuwo") || lower.Contains("kwmusic")) return "酷我音乐";
        if (lower.Contains("soda")) return "汽水音乐";
        if (lower.Contains("bilibili")) return "哔哩哔哩";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("potplayer")) return "PotPlayer";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("foobar")) return "foobar2000";

        var clean = aumid;
        var bang = clean.IndexOf('!');
        if (bang > 0) clean = clean[..bang];
        if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            clean = clean[..^4];
        return clean;
    }

    public void Dispose()
    {
        _disposed = true;
        _reconcileTimer?.Dispose();
        foreach (var s in _attachedSessions)
        {
            try
            {
                s.MediaPropertiesChanged -= OnSessionPropertyChanged;
                s.PlaybackInfoChanged -= OnSessionPropertyChanged;
                s.TimelinePropertiesChanged -= OnSessionPropertyChanged;
            }
            catch { }
        }
        _attachedSessions.Clear();
        if (_manager != null)
        {
            try
            {
                _manager.CurrentSessionChanged -= OnSessionsChanged;
                _manager.SessionsChanged -= OnSessionsChanged;
            }
            catch { }
        }
    }
}
