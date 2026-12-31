using System.Text.Json;
using System.Text.Json.Serialization;

namespace LanMediaController.Models;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static long NowMillis() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string FormatSeconds(double seconds)
    {
        var clamped = Math.Max(0, (int)Math.Floor(seconds));
        var hours = clamped / 3600;
        var mins = (clamped % 3600) / 60;
        var secs = clamped % 60;
        return hours > 0 ? $"{hours}:{mins:D2}:{secs:D2}" : $"{mins:D2}:{secs:D2}";
    }

    public static string PlatformDisplayName(string platform) => platform.ToLowerInvariant() switch
    {
        "windows" => "Windows",
        "macos" => "macOS",
        "ios" => "iOS",
        "android" => "Android",
        _ => platform
    };
}

public sealed class PlayerState
{
    public string SourceId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public bool IsPlaying { get; set; }
    public double Position { get; set; }
    public double Duration { get; set; }
    public bool HasMedia { get; set; }
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();

    public double LivePosition(long nowMs)
    {
        if (!HasMedia && Duration <= 0) return 0;
        var basePos = Math.Max(0, Position);
        if (!IsPlaying)
            return Duration > 0 ? Math.Min(Duration, basePos) : basePos;

        var elapsed = Math.Max(0, (nowMs - UpdatedAt) / 1000.0);
        var current = basePos + elapsed;
        return Duration > 0 ? Math.Min(Duration, current) : current;
    }

    public string DisplayTrackLine()
    {
        if (!HasMedia && string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(AppName))
            return "暂无正在播放的媒体";
        var main = Title.Trim();
        if (!string.IsNullOrWhiteSpace(Artist))
            main = string.IsNullOrEmpty(main) ? Artist.Trim() : $"{main} - {Artist.Trim()}";
        if (string.IsNullOrEmpty(main))
            return IsPlaying ? "正在播放" : "已暂停";
        return main;
    }

    public PlayerState Clone() => new()
    {
        SourceId = SourceId,
        AppName = AppName,
        Title = Title,
        Artist = Artist,
        IsPlaying = IsPlaying,
        Position = Position,
        Duration = Duration,
        HasMedia = HasMedia,
        UpdatedAt = UpdatedAt
    };
}

public sealed class CommandPacket
{
    public int V { get; set; } = 3;
    public string CmdId { get; set; } = "";
    public string TargetDeviceId { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string Action { get; set; } = "toggle";
    public double Position { get; set; }
    public long Ts { get; set; }
}

public sealed class DeviceAnnouncement
{
    public int V { get; set; } = 3;
    public int? ProtocolRev { get; set; }
    public bool Announce { get; set; }
    public string DeviceId { get; set; } = "";
    public string Alias { get; set; } = "";
    public string Platform { get; set; } = "windows";
    public string LanName { get; set; } = "";
    public string Ip { get; set; } = "";
    public string Subnet { get; set; } = "";
    public int Port { get; set; } = 53318;
    public int? StreamPort { get; set; }
    public long Ts { get; set; }
    public List<string>? Capabilities { get; set; }
    public PlayerState Player { get; set; } = new();
    public List<PlayerState>? Sources { get; set; }
    public List<CommandPacket>? PendingCommands { get; set; }
}

public sealed class DeviceRecord
{
    public string DeviceId { get; set; } = "";
    public string Alias { get; set; } = "";
    public string Platform { get; set; } = "windows";
    public string LanName { get; set; } = "";
    public string Ip { get; set; } = "";
    public string Subnet { get; set; } = "";
    public int Port { get; set; } = 53318;
    public int StreamPort { get; set; } = 53319;
    public long LastSeen { get; set; }
    public long LastPacketTs { get; set; }
    public int ProtocolRev { get; set; } = 3;
    public List<string> Capabilities { get; set; } = new();

    public DeviceRecord Snapshot()
    {
        var copy = (DeviceRecord)MemberwiseClone();
        copy.Player = Player.Clone();
        copy.Sources = Sources.Select(source => source.Clone()).ToList();
        copy.Capabilities = new List<string>(Capabilities);
        return copy;
    }

    public PlayerState Player { get; set; } = new();
    public List<PlayerState> Sources { get; set; } = new();
}

public sealed class AppConfig
{
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public bool AllowRemotePower { get; set; } = true;
    public bool AllowRemoteProcess { get; set; } = true;
    public bool AllowRemoteScreen { get; set; } = true;
    public bool AutoClipboardSync { get; set; } = false;
}

public sealed class LeaseRequest
{
    public string ClientId { get; set; } = "";
    public List<string> Topics { get; set; } = new();
    public int TtlMs { get; set; } = 8000;
}

public sealed class LeaseResponse
{
    public bool Ok { get; set; } = true;
    public List<string> ActiveTopics { get; set; } = new();
    public int TtlMs { get; set; } = 8000;
}

public sealed class AudioDeviceInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "output";
    public bool IsDefault { get; set; }
}

public sealed class AudioSessionInfo
{
    public string Id { get; set; } = "";
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public double Volume { get; set; } = 1.0;
    public bool Muted { get; set; }
    public bool Active { get; set; }
}

public sealed class AudioSnapshot
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public bool Supported { get; set; } = true;
    public bool SupportsAppMixer { get; set; }
    public string Note { get; set; } = "";
    public double MasterVolume { get; set; }
    public bool MasterMuted { get; set; }
    public List<AudioDeviceInfo> Devices { get; set; } = new();
    public List<AudioSessionInfo> Sessions { get; set; } = new();
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();
}

public sealed class AudioActionRequest
{
    public string Action { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string SessionId { get; set; } = "";
    public double Value { get; set; }
    public bool Muted { get; set; }
}

public sealed class DisplayInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Brightness { get; set; } = 1.0;
    public bool SupportsBrightness { get; set; }
    public bool IsPrimary { get; set; }
}

public sealed class DisplayPowerSnapshot
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public bool Supported { get; set; } = true;
    public bool AllowRemotePower { get; set; } = true;
    public bool KeepAwake { get; set; }
    public string PendingPowerAction { get; set; } = "";
    public int PendingPowerRemainingSec { get; set; }
    public string Note { get; set; } = "";
    public List<DisplayInfo> Displays { get; set; } = new();
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();
}

public sealed class DisplayPowerActionRequest
{
    public string Action { get; set; } = "";
    public string DisplayId { get; set; } = "";
    public double Value { get; set; }
    public bool Enabled { get; set; }
    public int DelaySec { get; set; } = 5;
}

public sealed class SystemMetrics
{
    public double CpuPct { get; set; }
    public long MemUsedMb { get; set; }
    public long MemTotalMb { get; set; }
    public double NetRxKbps { get; set; }
    public double NetTxKbps { get; set; }
    public double DiskReadKbps { get; set; }
    public double DiskWriteKbps { get; set; }
    public int ProcessCount { get; set; }
    public long UptimeSec { get; set; }
}

public sealed class ProcessItem
{
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public double CpuPct { get; set; }
    public double MemMb { get; set; }
    public int Threads { get; set; }
    public bool HasWindow { get; set; }
    public bool IsProtected { get; set; }
    public bool CanFocus { get; set; }
    public string Path { get; set; } = "";
}

public sealed class LaunchableApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Subtitle { get; set; } = "";
}

public sealed class ProcessSnapshot
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public bool Supported { get; set; } = true;
    public bool AllowRemoteProcess { get; set; } = true;
    public long Rev { get; set; }
    public bool Unchanged { get; set; }
    public SystemMetrics Metrics { get; set; } = new();
    public List<ProcessItem> Processes { get; set; } = new();
    public List<LaunchableApp> Apps { get; set; } = new();
    public string Note { get; set; } = "";
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();
}

public sealed class ProcessActionRequest
{
    public string Action { get; set; } = "";
    public int Pid { get; set; }
    public string AppId { get; set; } = "";
}

public sealed class ClipboardSnapshot
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public bool Supported { get; set; } = true;
    public string Text { get; set; } = "";
    public string Hash { get; set; } = "";
    public bool AutoSyncEnabled { get; set; }
    public string SourceAlias { get; set; } = "";
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();
}

public sealed class ClipboardPushRequest
{
    public string Text { get; set; } = "";
    public string Hash { get; set; } = "";
    public string SourceDeviceId { get; set; } = "";
    public string SourceAlias { get; set; } = "";
    public bool Auto { get; set; }
}

public sealed class OpenUrlRequest
{
    public string Url { get; set; } = "";
}

public sealed class QuickActionItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Category { get; set; } = "";
}

public sealed class ReceivedFileRecord
{
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public string SavedPath { get; set; } = "";
    public string SenderAlias { get; set; } = "";
    public long ReceivedAt { get; set; }
}

public sealed class ToolsSnapshot
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public bool Supported { get; set; } = true;
    public bool AutoClipboardSync { get; set; }
    public string ClipboardPreview { get; set; } = "";
    public string ClipboardHash { get; set; } = "";
    public string ReceiveDir { get; set; } = "";
    public List<QuickActionItem> Actions { get; set; } = new();
    public List<ReceivedFileRecord> RecentFiles { get; set; } = new();
    public string Note { get; set; } = "";
    public long UpdatedAt { get; set; } = ProtocolJson.NowMillis();
}

public sealed class ToolRunRequest
{
    public string ActionId { get; set; } = "";
}

public sealed class ToolActionResult
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public string Message { get; set; } = "";
    public string SavedPath { get; set; } = "";
    public long SizeBytes { get; set; }
}
