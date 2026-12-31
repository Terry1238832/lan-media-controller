using System.Net;
using System.Net.Sockets;
using LanMediaController.Models;

namespace LanMediaController.Services;

/// <summary>
/// Lease-driven on-demand telemetry scheduler + private-LAN anti-CSRF guard.
/// Ensures zero background sampling when no control client holds an active lease.
/// </summary>
public sealed class LeaseManager
{
    public const string ClientHeaderName = "X-LMC-Client";
    public const string ClientHeaderValue = "soundisle-v4";
    public const int DefaultTtlMs = 8000;
    public const int MinTtlMs = 2000;
    public const int MaxTtlMs = 20000;

    private readonly object _lock = new();
    private readonly Dictionary<(string clientId, string topic), long> _leases = new();
    private readonly HashSet<string> _activeTopics = new(StringComparer.OrdinalIgnoreCase);

    public event Action<string, bool>? TopicActivationChanged;

    public LeaseResponse Renew(string clientId, IEnumerable<string> topics, int ttlMs = DefaultTtlMs, long? nowMs = null)
    {
        var cid = (clientId ?? "").Trim();
        var now = nowMs ?? ProtocolJson.NowMillis();
        var clampedTtl = Math.Clamp(ttlMs <= 0 ? DefaultTtlMs : ttlMs, MinTtlMs, MaxTtlMs);
        var expiresAt = now + clampedTtl;

        List<(string topic, bool active)> changes;
        List<string> snapshot;
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(cid))
            {
                // Replace this client's topic set so switching tabs immediately drops previous topics.
                var normalized = topics
                    .Select(t => (t ?? "").Trim().ToLowerInvariant())
                    .Where(t => t.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var staleClientKeys = _leases.Keys
                    .Where(k => string.Equals(k.clientId, cid, StringComparison.OrdinalIgnoreCase) && !normalized.Contains(k.topic))
                    .ToList();
                foreach (var key in staleClientKeys)
                    _leases.Remove(key);

                foreach (var topic in normalized)
                    _leases[(cid, topic)] = expiresAt;
            }
            (changes, snapshot) = RecomputeLocked(now);
        }

        EmitChanges(changes);
        return new LeaseResponse { Ok = true, ActiveTopics = snapshot, TtlMs = clampedTtl };
    }

    public LeaseResponse Release(string clientId, long? nowMs = null)
    {
        var cid = (clientId ?? "").Trim();
        var now = nowMs ?? ProtocolJson.NowMillis();
        List<(string topic, bool active)> changes;
        List<string> snapshot;
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(cid))
            {
                var keys = _leases.Keys
                    .Where(k => string.Equals(k.clientId, cid, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var key in keys)
                    _leases.Remove(key);
            }
            (changes, snapshot) = RecomputeLocked(now);
        }

        EmitChanges(changes);
        return new LeaseResponse { Ok = true, ActiveTopics = snapshot, TtlMs = DefaultTtlMs };
    }

    public void PruneExpired(long? nowMs = null)
    {
        var now = nowMs ?? ProtocolJson.NowMillis();
        List<(string topic, bool active)> changes;
        lock (_lock)
        {
            (changes, _) = RecomputeLocked(now);
        }
        EmitChanges(changes);
    }

    public bool HasActiveLease(string topic, long? nowMs = null)
    {
        if (string.IsNullOrWhiteSpace(topic)) return false;
        PruneExpired(nowMs);
        lock (_lock)
        {
            return _activeTopics.Contains(topic.Trim().ToLowerInvariant());
        }
    }

    public bool HasAnyLease(long? nowMs = null)
    {
        PruneExpired(nowMs);
        lock (_lock)
        {
            return _activeTopics.Count > 0;
        }
    }

    public List<string> GetActiveTopics(long? nowMs = null)
    {
        PruneExpired(nowMs);
        lock (_lock)
        {
            return _activeTopics.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    private (List<(string topic, bool active)> changes, List<string> activeList) RecomputeLocked(long now)
    {
        var expired = _leases.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList();
        foreach (var key in expired)
            _leases.Remove(key);

        var nextActive = _leases.Keys.Select(k => k.topic).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changes = new List<(string, bool)>();
        foreach (var added in nextActive)
        {
            if (!_activeTopics.Contains(added))
                changes.Add((added, true));
        }
        foreach (var removed in _activeTopics)
        {
            if (!nextActive.Contains(removed))
                changes.Add((removed, false));
        }

        _activeTopics.Clear();
        foreach (var t in nextActive)
            _activeTopics.Add(t);

        return (changes, _activeTopics.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private void EmitChanges(List<(string topic, bool active)> changes)
    {
        var handler = TopicActivationChanged;
        if (handler == null || changes.Count == 0) return;
        foreach (var (topic, active) in changes)
        {
            try { handler(topic, active); } catch { }
        }
    }

    /// <summary>
    /// Allows only RFC1918 private LAN addresses, link-local, and loopback to protect unauthenticated home LAN routes.
    /// </summary>
    public static bool IsPrivateLanAddress(string? rawIp)
    {
        if (string.IsNullOrWhiteSpace(rawIp)) return false;
        var text = rawIp.Trim();
        var pct = text.IndexOf('%');
        if (pct >= 0) text = text[..pct];
        if (!IPAddress.TryParse(text, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal) return true;
            var b = ip.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC; // fc00::/7 unique local address
        }

        return false;
    }

    public static bool HasValidClientHeader(Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue(ClientHeaderName, out var val)) return false;
        return string.Equals(val.Trim(), ClientHeaderValue, StringComparison.OrdinalIgnoreCase);
    }
}
