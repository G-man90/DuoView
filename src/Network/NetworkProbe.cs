using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DuoView.Network;

internal sealed record LocalAddress(string Ip, bool IsVirtual);

/// <summary>Finds the addresses an iPad could reach, best first.</summary>
internal static class NetworkProbe
{
    public const string HotspotAddress = "192.168.137.1";

    private const string SoftApPrefix = "192.168.137.";

    private static readonly string[] VirtualHints =
    [
        "vethernet", "hyper-v", "virtualbox", "vmware", "wsl", "docker",
        "loopback", "tap-", "tunnel", "npcap", "bluetooth",
        "vpn", "zerotier", "tailscale", "wireguard"
    ];

    private static readonly string[] UsbTetherHints =
        ["remote ndis", "rndis", "internet sharing device", "usb ncm", "usbncm", "ncm device"];

    private static bool LooksUsbTether(NetworkInterface nic) =>
        UsbTetherHints.Any(hint => nic.Description.Contains(hint, StringComparison.OrdinalIgnoreCase));

    public static List<LocalAddress> Addresses()
    {
        var found = new List<(LocalAddress Address, int Rank)>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

            IPInterfaceProperties props;
            try { props = nic.GetIPProperties(); }
            catch { continue; }

            var isVirtual = LooksVirtual(nic);
            var isUsb = !isVirtual && LooksUsbTether(nic);

            foreach (var unicast in props.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                var ip = unicast.Address.ToString();
                if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue; // link-local, no DHCP
                if (ip == "127.0.0.1") continue;

                var isSoftAp = ip.StartsWith(SoftApPrefix, StringComparison.Ordinal);

                found.Add((
                    new LocalAddress(ip, isVirtual),
                    isUsb ? -1 : Rank(nic, isSoftAp, isVirtual)));
            }
        }

        return found
            .OrderBy(x => x.Rank)
            .ThenBy(x => Numeric(x.Address.Ip))
            .Select(x => x.Address)
            .ToList();
    }

    /// <summary>Lower is better. The iPad joined one network, so guess which.</summary>
    private static int Rank(NetworkInterface nic, bool isSoftAp, bool isVirtual)
    {
        if (isSoftAp) return 0;   // our own hotspot: the iPad is certainly on it
        if (isVirtual) return 4;  // reachable from this PC only

        return nic.NetworkInterfaceType switch
        {
            NetworkInterfaceType.Wireless80211 => 1,
            NetworkInterfaceType.Ethernet
                or NetworkInterfaceType.GigabitEthernet
                or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.FastEthernetFx => 2,
            _ => 3
        };
    }

    private static bool LooksVirtual(NetworkInterface nic) =>
        nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp
        || VirtualHints.Any(hint =>
               nic.Name.Contains(hint, StringComparison.OrdinalIgnoreCase)
               || nic.Description.Contains(hint, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sorts 192.168.1.9 before 192.168.1.10, which a text sort does not.</summary>
    private static long Numeric(string ip)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4) return long.MaxValue;

        long value = 0;
        foreach (var part in parts)
        {
            if (!byte.TryParse(part, out var octet)) return long.MaxValue;
            value = (value << 8) | octet;
        }
        return value;
    }
}
