using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LanMediaController.Services;

public sealed class NetworkSnapshot
{
    public string Ip { get; init; } = "";
    public string Subnet { get; init; } = "";
    public string InterfaceLabel { get; init; } = "";
    public List<string> BroadcastAddresses { get; init; } = new() { "255.255.255.255" };
}

public static class WindowsNetworkInfo
{
    // Reading the current WLAN connection (even just its SSID) invokes Windows
    // location access. Adapter type and unicast addresses are enough for discovery.
    public static NetworkSnapshot ReadSnapshot()
    {
        var (ip, subnet, label, broadcasts) = ReadIPv4Interfaces();
        return new NetworkSnapshot
        {
            Ip = ip,
            Subnet = subnet,
            InterfaceLabel = label,
            BroadcastAddresses = broadcasts
        };
    }

    private static (string ip, string subnet, string ifaceLabel, List<string> broadcasts) ReadIPv4Interfaces()
    {
        var primaryIp = "";
        var primarySubnet = "";
        var primaryLabel = "";
        var broadcasts = new HashSet<string> { "255.255.255.255" };

        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                         && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ThenByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);

            foreach (var nic in nics)
            {
                var desc = (nic.Description + " " + nic.Name).ToLowerInvariant();
                if (desc.Contains("virtual") || desc.Contains("vmware") || desc.Contains("hyper-v")
                    || desc.Contains("wsl") || desc.Contains("vethernet") || desc.Contains("radmin")
                    || desc.Contains("zerotier") || desc.Contains("tailscale") || desc.Contains("wireguard")
                    || desc.Contains("tap-") || desc.Contains("wintun") || desc.Contains("openvpn"))
                    continue;

                var props = nic.GetIPProperties();
                foreach (var uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ipBytes = uni.Address.GetAddressBytes();
                    if (ipBytes[0] == 127 || (ipBytes[0] == 169 && ipBytes[1] == 254)) continue;

                    var ipStr = uni.Address.ToString();
                    if (string.IsNullOrEmpty(primaryIp))
                    {
                        primaryIp = ipStr;
                        primarySubnet = $"{ipBytes[0]}.{ipBytes[1]}.{ipBytes[2]}";
                        primaryLabel = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "有线网络";
                    }

                    if (uni.IPv4Mask != null)
                    {
                        var maskBytes = uni.IPv4Mask.GetAddressBytes();
                        if (maskBytes.Length == 4)
                        {
                            var bcastBytes = new byte[4];
                            for (int i = 0; i < 4; i++)
                                bcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                            broadcasts.Add(new IPAddress(bcastBytes).ToString());
                        }
                    }
                }
            }
        }
        catch
        {
        }

        return (primaryIp, primarySubnet, primaryLabel, broadcasts.ToList());
    }
}
