using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Binary TCP 53319 remote desktop framing protocol shared across Windows, macOS, iOS, and Android.
/// Wire header (12 bytes):
///   [0..1] Magic = 0x4C, 0x4D ("LM")
///   [2]    Type  (ScreenFrameType)
///   [3]    Flags (bit 0 = keyframe, bits 4..5 = codec: 0x00 H.264 / 0x10 Adaptive JPEG)
///   [4..7] Seq   (u32 BE)
///   [8..11] Length (u32 BE, max 16 MiB)
/// </summary>
public static class ScreenStreamProtocol
{
    public const int DefaultStreamPort = 53319;
    public const byte Magic0 = 0x4C; // 'L'
    public const byte Magic1 = 0x4D; // 'M'
    public const int HeaderSize = 12;
    public const int VideoMetaSize = 8;
    public const int MaxPayloadBytes = 16 * 1024 * 1024;
    public const int AckTimeoutMs = 3500;

    public const byte FlagKeyframe = 0x01;
    public const byte FlagCodecJpeg = 0x10;
    public const byte FlagCodecH264 = 0x00;

    public const byte TypeHelloConfig = 0x01;
    public const byte TypeVideoFrame = 0x02;
    public const byte TypeInputMouse = 0x03;
    public const byte TypeInputKey = 0x04;
    public const byte TypeInputText = 0x05;
    public const byte TypeKeepAliveAck = 0x06;
    public const byte TypeReconfig = 0x07;
    public const byte TypeHostStatus = 0x08;

    // Mouse event kinds
    public const byte MouseMove = 0;
    public const byte MouseLeftDown = 1;
    public const byte MouseLeftUp = 2;
    public const byte MouseRightDown = 3;
    public const byte MouseRightUp = 4;
    public const byte MouseMiddleDown = 5;
    public const byte MouseMiddleUp = 6;
    public const byte MouseWheel = 7;
    public const byte MouseDoubleClick = 8;

    // Key event kinds
    public const byte KeyDown = 0;
    public const byte KeyUp = 1;
    public const byte KeyTap = 2;

    // Modifier bitmask
    public const byte ModCtrl = 1;
    public const byte ModShift = 2;
    public const byte ModAlt = 4;
    public const byte ModMeta = 8;

    // Canonical cross-platform key codes (ASCII A-Z / 0-9 + special + semantic shortcuts)
    public const ushort KeyEscape = 1;
    public const ushort KeyReturn = 2;
    public const ushort KeyTab = 3;
    public const ushort KeyBackspace = 4;
    public const ushort KeyDelete = 5;
    public const ushort KeySpace = 6;
    public const ushort KeyLeft = 10;
    public const ushort KeyRight = 11;
    public const ushort KeyUpKey = 12;
    public const ushort KeyDownKey = 13;
    public const ushort KeyHome = 14;
    public const ushort KeyEnd = 15;
    public const ushort KeyPageUp = 16;
    public const ushort KeyPageDown = 17;
    public const ushort KeyInsert = 18;
    public const ushort KeyCopy = 100;
    public const ushort KeyPaste = 101;
    public const ushort KeyUndo = 102;
    public const ushort KeySelectAll = 103;
    public const ushort KeyTaskSwitch = 104;
    public const ushort KeyShowDesktop = 105;
    public const ushort KeySearch = 106;
    public const ushort KeyCloseWindow = 107;
    public const ushort KeyMinus = 120;
    public const ushort KeyEqual = 121;
    public const ushort KeyLeftBracket = 122;
    public const ushort KeyRightBracket = 123;
    public const ushort KeyBackslash = 124;
    public const ushort KeySemicolon = 125;
    public const ushort KeyQuote = 126;
    public const ushort KeyGrave = 127;
    public const ushort KeyComma = 128;
    public const ushort KeyPeriod = 129;
    public const ushort KeySlash = 130;

    public static byte[] EncodeFrame(byte type, byte flags, uint seq, ReadOnlySpan<byte> payload)
    {
        var outBuf = new byte[HeaderSize + payload.Length];
        outBuf[0] = Magic0;
        outBuf[1] = Magic1;
        outBuf[2] = type;
        outBuf[3] = flags;
        BinaryPrimitives.WriteUInt32BigEndian(outBuf.AsSpan(4, 4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(outBuf.AsSpan(8, 4), (uint)payload.Length);
        if (payload.Length > 0) payload.CopyTo(outBuf.AsSpan(HeaderSize));
        return outBuf;
    }

    public static async Task WriteFrameAsync(Stream stream, byte type, byte flags, uint seq, byte[] payload, CancellationToken ct)
    {
        var header = new byte[HeaderSize];
        header[0] = Magic0;
        header[1] = Magic1;
        header[2] = type;
        header[3] = flags;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), (uint)payload.Length);
        await stream.WriteAsync(header, ct);
        if (payload.Length > 0)
            await stream.WriteAsync(payload, ct);
        await stream.FlushAsync(ct);
    }

    public static async Task<ScreenFrame?> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[HeaderSize];
        if (!await ReadExactAsync(stream, header, HeaderSize, ct)) return null;
        if (header[0] != Magic0 || header[1] != Magic1) return null;

        byte type = header[2];
        byte flags = header[3];
        uint seq = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4, 4));
        uint len = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8, 4));
        if (len > MaxPayloadBytes) return null;

        var payload = len == 0 ? Array.Empty<byte>() : new byte[len];
        if (len > 0 && !await ReadExactAsync(stream, payload, (int)len, ct)) return null;
        return new ScreenFrame(type, flags, seq, payload);
    }

    public static byte[] EncodeVideoPayload(
        ushort width, ushort height, byte displayIndex, byte displayCount, byte fpsNow, ReadOnlySpan<byte> imageBytes)
    {
        var payload = new byte[VideoMetaSize + imageBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(0, 2), width);
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(2, 2), height);
        payload[4] = displayIndex;
        payload[5] = displayCount;
        payload[6] = fpsNow;
        payload[7] = 0;
        imageBytes.CopyTo(payload.AsSpan(VideoMetaSize));
        return payload;
    }

    public static bool TryDecodeVideoMeta(
        byte[] payload, out ushort width, out ushort height, out byte displayIndex, out byte displayCount, out byte fpsNow)
    {
        if (payload.Length < VideoMetaSize)
        {
            width = height = 0;
            displayIndex = displayCount = fpsNow = 0;
            return false;
        }
        width = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(0, 2));
        height = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(2, 2));
        displayIndex = payload[4];
        displayCount = payload[5];
        fpsNow = payload[6];
        return true;
    }

    public static byte[] EncodeMousePayload(
        byte eventType, double normX, double normY, short wheelDelta = 0, short wheelHDelta = 0, byte displayIndex = 0, byte buttons = 0)
    {
        var buf = new byte[12];
        buf[0] = eventType;
        buf[1] = buttons;
        ushort ux = (ushort)Math.Clamp((int)Math.Round(normX * 65535.0), 0, 65535);
        ushort uy = (ushort)Math.Clamp((int)Math.Round(normY * 65535.0), 0, 65535);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), ux);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), uy);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(6, 2), wheelDelta);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(8, 2), wheelHDelta);
        buf[10] = displayIndex;
        buf[11] = 0;
        return buf;
    }

    public static bool TryDecodeMousePayload(
        byte[] payload, out byte eventType, out double normX, out double normY, out short wheelDelta, out short wheelHDelta, out byte displayIndex)
    {
        if (payload.Length < 12)
        {
            eventType = displayIndex = 0;
            normX = normY = 0;
            wheelDelta = wheelHDelta = 0;
            return false;
        }
        eventType = payload[0];
        normX = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(2, 2)) / 65535.0;
        normY = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(4, 2)) / 65535.0;
        wheelDelta = BinaryPrimitives.ReadInt16BigEndian(payload.AsSpan(6, 2));
        wheelHDelta = BinaryPrimitives.ReadInt16BigEndian(payload.AsSpan(8, 2));
        displayIndex = payload[10];
        return true;
    }

    public static byte[] EncodeKeyPayload(byte eventType, byte modifiers, ushort canonicalKey)
    {
        var buf = new byte[6];
        buf[0] = eventType;
        buf[1] = modifiers;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), canonicalKey);
        return buf;
    }

    public static bool TryDecodeKeyPayload(byte[] payload, out byte eventType, out byte modifiers, out ushort canonicalKey)
    {
        if (payload.Length < 4)
        {
            eventType = modifiers = 0;
            canonicalKey = 0;
            return false;
        }
        eventType = payload[0];
        modifiers = payload[1];
        canonicalKey = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(2, 2));
        return true;
    }

    public static byte[] EncodeKeepAlive(uint lastSeq)
    {
        var buf = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, lastSeq);
        return buf;
    }

    public static byte[] EncodeJson<T>(T value) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, ProtocolJson.Options));

    public static T? DecodeJson<T>(byte[] payload)
    {
        if (payload.Length == 0) return default;
        try { return JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(payload), ProtocolJson.Options); }
        catch { return default; }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buf, int count, CancellationToken ct)
    {
        int read = 0;
        while (read < count)
        {
            int n = await stream.ReadAsync(buf.AsMemory(read, count - read), ct);
            if (n <= 0) return false;
            read += n;
        }
        return true;
    }
}

public readonly record struct ScreenFrame(byte Type, byte Flags, uint Seq, byte[] Payload);

public sealed class ScreenHelloConfig
{
    public string Client { get; set; } = LeaseManager.ClientHeaderValue;
    public int DisplayIndex { get; set; }
    public int MaxWidth { get; set; } = 1280;
    public int MaxFps { get; set; } = 24;
    public int Quality { get; set; } = 72;
    public string Codec { get; set; } = "auto";
}

public sealed class ScreenDisplayDescriptor
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsPrimary { get; set; }
}

public sealed class ScreenHostStatus
{
    public bool Ok { get; set; } = true;
    public string Error { get; set; } = "";
    public string HostPlatform { get; set; } = "windows";
    public string Codec { get; set; } = "jpeg";
    public bool InputAllowed { get; set; } = true;
    public int ActiveDisplayIndex { get; set; }
    public List<ScreenDisplayDescriptor> Displays { get; set; } = new();
    public string Note { get; set; } = "";
}
