using System.Diagnostics;
using System.Runtime.InteropServices;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Zero-polling on-demand Windows CoreAudio service:
/// - Master volume & mute
/// - Output device enumeration & switching
/// - Per-application audio session volume & mute (IAudioSessionManager2)
/// All COM handles are acquired on demand and immediately released.
/// </summary>
public sealed class WindowsAudioService
{
    private const int DataFlowRender = 0;
    private const int DeviceStateActive = 0x00000001;
    private const int RoleConsole = 0;
    private const int RoleMultimedia = 1;
    private const int RoleCommunications = 2;
    private const int ClsCtxAll = 23;
    private const int StgmRead = 0;

    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid ClsidPolicyConfig = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private static readonly Guid IidAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly Guid IidAudioSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly PropertyKey PkeyDeviceFriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private readonly object _lock = new();

    public AudioSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            return ReadSnapshotCore();
        }
    }

    public AudioSnapshot ExecuteAction(AudioActionRequest req)
    {
        lock (_lock)
        {
            string error = "";
            try
            {
                var action = (req.Action ?? "").Trim().ToLowerInvariant();
                switch (action)
                {
                    case "setmastervolume":
                        SetMasterVolume(Math.Clamp((float)req.Value, 0f, 1f));
                        break;
                    case "setmastermute":
                        SetMasterMute(req.Muted);
                        break;
                    case "setdefaultdevice":
                        if (!string.IsNullOrWhiteSpace(req.DeviceId))
                            SetDefaultOutputDevice(req.DeviceId.Trim());
                        else
                            error = "缺少音频设备 ID";
                        break;
                    case "setsessionvolume":
                        if (!string.IsNullOrWhiteSpace(req.SessionId))
                            SetSessionVolume(req.SessionId.Trim(), Math.Clamp((float)req.Value, 0f, 1f));
                        else
                            error = "缺少应用会话 ID";
                        break;
                    case "setsessionmute":
                        if (!string.IsNullOrWhiteSpace(req.SessionId))
                            SetSessionMute(req.SessionId.Trim(), req.Muted);
                        else
                            error = "缺少应用会话 ID";
                        break;
                    default:
                        error = "未知音频指令";
                        break;
                }
            }
            catch (Exception ex)
            {
                error = $"音频操作失败：{ex.Message}";
            }

            var snap = ReadSnapshotCore();
            if (!string.IsNullOrEmpty(error))
            {
                snap.Ok = false;
                snap.Error = error;
            }
            return snap;
        }
    }

    private AudioSnapshot ReadSnapshotCore()
    {
        var snap = new AudioSnapshot
        {
            Supported = true,
            SupportsAppMixer = true,
            Note = "Windows 原生支持主音量、输出设备切换与分应用独立混音",
            UpdatedAt = ProtocolJson.NowMillis()
        };

        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? defaultDev = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator == null)
            {
                snap.Ok = false;
                snap.Error = "无法初始化 Windows 音频接口";
                return snap;
            }

            string defaultId = "";
            if (enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out defaultDev) == 0 && defaultDev != null)
            {
                if (defaultDev.GetId(out var id) == 0 && !string.IsNullOrEmpty(id))
                    defaultId = id;

                ReadEndpointVolume(defaultDev, snap);
                ReadAudioSessions(defaultDev, snap);
            }

            ReadOutputDevices(enumerator, defaultId, snap);
        }
        catch (Exception ex)
        {
            snap.Ok = false;
            snap.Error = ex.Message;
        }
        finally
        {
            ReleaseCom(defaultDev);
            ReleaseCom(enumerator);
        }

        return snap;
    }

    private static void ReadEndpointVolume(IMMDevice device, AudioSnapshot snap)
    {
        object? raw = null;
        try
        {
            var iid = IidAudioEndpointVolume;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out raw) == 0 && raw is IAudioEndpointVolume vol)
            {
                if (vol.GetMasterVolumeLevelScalar(out float level) == 0)
                    snap.MasterVolume = Math.Round(Math.Clamp(level, 0f, 1f), 3);
                if (vol.GetMute(out bool muted) == 0)
                    snap.MasterMuted = muted;
            }
        }
        finally
        {
            ReleaseCom(raw);
        }
    }

    private static void ReadOutputDevices(IMMDeviceEnumerator enumerator, string defaultId, AudioSnapshot snap)
    {
        IMMDeviceCollection? collection = null;
        try
        {
            if (enumerator.EnumAudioEndpoints(DataFlowRender, DeviceStateActive, out collection) != 0 || collection == null)
                return;
            if (collection.GetCount(out uint count) != 0)
                return;

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? dev = null;
                IPropertyStore? store = null;
                try
                {
                    if (collection.Item(i, out dev) != 0 || dev == null) continue;
                    if (dev.GetId(out var id) != 0 || string.IsNullOrWhiteSpace(id)) continue;
                    string name = "音频输出设备";
                    if (dev.OpenPropertyStore(StgmRead, out store) == 0 && store != null)
                    {
                        var key = PkeyDeviceFriendlyName;
                        if (store.GetValue(ref key, out var pv) == 0)
                        {
                            try
                            {
                                var str = pv.GetString();
                                if (!string.IsNullOrWhiteSpace(str)) name = str.Trim();
                            }
                            finally
                            {
                                pv.Clear();
                            }
                        }
                    }

                    snap.Devices.Add(new AudioDeviceInfo
                    {
                        Id = id,
                        Name = name,
                        Kind = "output",
                        IsDefault = string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase)
                    });
                }
                finally
                {
                    ReleaseCom(store);
                    ReleaseCom(dev);
                }
            }
        }
        finally
        {
            ReleaseCom(collection);
        }
    }

    private static void ReadAudioSessions(IMMDevice device, AudioSnapshot snap)
    {
        object? rawMgr = null;
        IAudioSessionEnumerator? sessionEnum = null;
        try
        {
            var iid = IidAudioSessionManager2;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out rawMgr) != 0 || rawMgr is not IAudioSessionManager2 mgr)
                return;
            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null)
                return;
            if (sessionEnum.GetCount(out int count) != 0)
                return;

            var merged = new Dictionary<string, AudioSessionInfo>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                IAudioSessionControl? ctrl = null;
                try
                {
                    if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                    if (ctrl is not IAudioSessionControl2 ctrl2) continue;
                    if (ctrl2.GetState(out int state) != 0 || state == 2) continue; // 2 = Expired

                    bool isSystem = ctrl2.IsSystemSoundsSession() == 0;
                    ctrl2.GetProcessId(out uint rawPid);
                    int pid = (int)rawPid;

                    string displayName = "";
                    try { ctrl2.GetDisplayName(out displayName); } catch { }

                    string key = isSystem ? "sys" : BuildAppGroupKey(pid, displayName, out var friendlyName);
                    if (isSystem) friendlyName = "系统提示音";

                    double volume = 1.0;
                    bool muted = false;
                    if (ctrl is ISimpleAudioVolume simple)
                    {
                        if (simple.GetMasterVolume(out float v) == 0) volume = Math.Round(Math.Clamp(v, 0f, 1f), 3);
                        if (simple.GetMute(out bool m) == 0) muted = m;
                    }

                    bool isActive = state == 1;
                    if (merged.TryGetValue(key, out var existing))
                    {
                        existing.Active |= isActive;
                        if (isActive)
                        {
                            existing.Volume = volume;
                            existing.Muted = muted;
                        }
                    }
                    else
                    {
                        merged[key] = new AudioSessionInfo
                        {
                            Id = key,
                            Pid = pid,
                            Name = friendlyName,
                            Volume = volume,
                            Muted = muted,
                            Active = isActive
                        };
                    }
                }
                finally
                {
                    ReleaseCom(ctrl);
                }
            }

            snap.Sessions = merged.Values
                .OrderByDescending(s => s.Active)
                .ThenBy(s => s.Id == "sys" ? 1 : 0)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        finally
        {
            ReleaseCom(sessionEnum);
            ReleaseCom(rawMgr);
        }
    }

    private void SetMasterVolume(float value)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? raw = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator == null) return;
            if (enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out dev) != 0 || dev == null) return;
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out raw) == 0 && raw is IAudioEndpointVolume vol)
            {
                var ctx = Guid.Empty;
                vol.SetMasterVolumeLevelScalar(value, ref ctx);
                if (value > 0.005f)
                    vol.SetMute(false, ref ctx);
            }
        }
        finally
        {
            ReleaseCom(raw);
            ReleaseCom(dev);
            ReleaseCom(enumerator);
        }
    }

    private void SetMasterMute(bool muted)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? raw = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator == null) return;
            if (enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out dev) != 0 || dev == null) return;
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out raw) == 0 && raw is IAudioEndpointVolume vol)
            {
                var ctx = Guid.Empty;
                vol.SetMute(muted, ref ctx);
            }
        }
        finally
        {
            ReleaseCom(raw);
            ReleaseCom(dev);
            ReleaseCom(enumerator);
        }
    }

    private void SetDefaultOutputDevice(string deviceId)
    {
        object? raw = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidPolicyConfig);
            if (type == null) return;
            raw = Activator.CreateInstance(type);
            if (raw is IPolicyConfig policy)
            {
                policy.SetDefaultEndpoint(deviceId, RoleConsole);
                policy.SetDefaultEndpoint(deviceId, RoleMultimedia);
                policy.SetDefaultEndpoint(deviceId, RoleCommunications);
            }
        }
        finally
        {
            ReleaseCom(raw);
        }
    }

    private void SetSessionVolume(string sessionKey, float value)
    {
        ForEachMatchingSession(sessionKey, simple =>
        {
            var ctx = Guid.Empty;
            simple.SetMasterVolume(value, ref ctx);
            if (value > 0.005f)
                simple.SetMute(false, ref ctx);
        });
    }

    private void SetSessionMute(string sessionKey, bool muted)
    {
        ForEachMatchingSession(sessionKey, simple =>
        {
            var ctx = Guid.Empty;
            simple.SetMute(muted, ref ctx);
        });
    }

    private static void ForEachMatchingSession(string targetKey, Action<ISimpleAudioVolume> apply)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? dev = null;
        object? rawMgr = null;
        IAudioSessionEnumerator? sessionEnum = null;
        try
        {
            enumerator = CreateEnumerator();
            if (enumerator == null) return;
            if (enumerator.GetDefaultAudioEndpoint(DataFlowRender, RoleMultimedia, out dev) != 0 || dev == null) return;
            var iid = IidAudioSessionManager2;
            if (dev.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out rawMgr) != 0 || rawMgr is not IAudioSessionManager2 mgr) return;
            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum == null) return;
            if (sessionEnum.GetCount(out int count) != 0) return;

            for (int i = 0; i < count; i++)
            {
                IAudioSessionControl? ctrl = null;
                try
                {
                    if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
                    if (ctrl is not IAudioSessionControl2 ctrl2) continue;
                    bool isSystem = ctrl2.IsSystemSoundsSession() == 0;
                    ctrl2.GetProcessId(out uint rawPid);
                    string displayName = "";
                    try { ctrl2.GetDisplayName(out displayName); } catch { }
                    string key = isSystem ? "sys" : BuildAppGroupKey((int)rawPid, displayName, out _);
                    if (string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase) && ctrl is ISimpleAudioVolume simple)
                    {
                        apply(simple);
                    }
                }
                finally
                {
                    ReleaseCom(ctrl);
                }
            }
        }
        finally
        {
            ReleaseCom(sessionEnum);
            ReleaseCom(rawMgr);
            ReleaseCom(dev);
            ReleaseCom(enumerator);
        }
    }

    private static string BuildAppGroupKey(int pid, string displayName, out string friendlyName)
    {
        string procName = "";
        try
        {
            if (pid > 0)
            {
                using var proc = Process.GetProcessById(pid);
                procName = (proc.ProcessName ?? "").Trim();
            }
        }
        catch { }

        friendlyName = FriendlyProcessName(procName, displayName, pid);
        if (!string.IsNullOrEmpty(procName))
            return "app:" + procName.ToLowerInvariant();
        return $"pid:{pid}";
    }

    private static string FriendlyProcessName(string procName, string displayName, int pid)
    {
        var lower = procName.ToLowerInvariant();
        if (lower == "chrome") return "Chrome";
        if (lower == "msedge") return "Edge";
        if (lower == "firefox") return "Firefox";
        if (lower == "qqmusic") return "QQ音乐";
        if (lower == "cloudmusic") return "网易云音乐";
        if (lower == "spotify") return "Spotify";
        if (lower == "applemusic") return "Apple Music";
        if (lower == "vlc") return "VLC";
        if (lower == "potplayermini64" || lower == "potplayermini") return "PotPlayer";
        if (lower == "bilibili") return "哔哩哔哩";
        if (lower == "wechat" || lower == "weixin") return "微信";
        if (lower == "discord") return "Discord";
        if (lower == "steam" || lower == "steamwebhelper") return "Steam";
        if (lower == "lanmediacontroller") return "声屿";
        if (!string.IsNullOrWhiteSpace(procName)) return procName;
        if (!string.IsNullOrWhiteSpace(displayName) && !displayName.StartsWith("@", StringComparison.Ordinal))
            return displayName.Trim();
        return $"进程 #{pid}";
    }

    private static IMMDeviceEnumerator? CreateEnumerator()
    {
        var type = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
        return type == null ? null : Activator.CreateInstance(type) as IMMDeviceEnumerator;
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); } catch { }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid fmtid;
        public uint pid;
        public PropertyKey(Guid fmtid, uint pid) { this.fmtid = fmtid; this.pid = pid; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr ptr;
        public IntPtr ptr2;

        public string? GetString() => vt == 31 && ptr != IntPtr.Zero ? Marshal.PtrToStringUni(ptr) : null;

        public void Clear()
        {
            try { PropVariantClear(ref this); } catch { }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint channelCount);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr audioSessionGuid, uint streamFlags, IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr audioSessionGuid, uint streamFlags, IntPtr audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int sessionCount, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingParam);
        [PreserveSig] int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out uint processId);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int def, out IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int def, out long defaultPeriod, out long minPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref long period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }
}
