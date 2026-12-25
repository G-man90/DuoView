using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace DuoView.Network;

/// <summary>
/// What the Wi-Fi adapter was doing before the hotspot started. Most laptop
/// cards run one Wi-Fi Direct network at a time, and this finds who has it.
/// </summary>
internal sealed record WifiPreflight(
    bool WifiAdapterFound,
    bool WifiAdapterUp,
    bool ForeignGroupActive,
    string? ForeignGroupAdapter,
    int? StationChannel,
    string? StationBand,
    string? StationSsid,
    IReadOnlyList<string> ConflictingApps,
    string? ForeignGroupSsid = null)
{
    public (string Detail, string Button, string Uri) SlotHolderFix()
    {
        var named = ForeignGroupSsid is null ? "" : $" ({ForeignGroupSsid})";

        if (ConflictingApps.Contains(Projecting))
            return ($"Windows' wireless display receiver is running its own network{named}, and this card runs " +
                    "one at a time. In Projecting to this PC, set the first option to 'Always Off', then switch " +
                    "Wi-Fi off and back on.",
                    "Open Projecting settings", "ms-settings:project");

        if (ConflictingApps.Any(a => a.Contains("Phone Link")))
            return ($"Another Wi-Fi Direct network{named} is running, and this card runs one at a time. " +
                    "On the Mobile devices page turn off 'Allow this PC to access your mobile devices', " +
                    "then switch Wi-Fi off and back on.",
                    "Open Mobile devices settings", "ms-settings:mobile-devices");

        return ($"Another Wi-Fi Direct network{named} is running, and this card runs one at a time. " +
                "Turn off Mobile hotspot and set Projecting to this PC to 'Always Off', then switch Wi-Fi off and back on.",
                "Open Projecting settings", "ms-settings:project");
    }

    private const string Projecting = "Projecting to this PC";

    /// <summary>5 GHz channels that need radar detection. A group owner cannot start on them.</summary>
    public bool StationOnDfsChannel => StationChannel is >= 52 and <= 144;

    /// <summary>Processes known to hold the Wi-Fi Direct group-owner slot, with a human name.</summary>
    private static readonly (string Process, string Name)[] KnownHolders =
    [
        ("CastSrv", Projecting),
        ("MiracastView", Projecting),
        ("WirelessDisplay", Projecting),
        ("CrossDeviceService", "Mobile devices (Phone Link)"),
        ("PhoneExperienceHost", "Phone Link"),
    ];

    public static WifiPreflight Capture()
    {
        bool adapterFound = false, adapterUp = false, foreign = false;
        string? foreignName = null;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                var isDirect = nic.Description.Contains("Wi-Fi Direct", StringComparison.OrdinalIgnoreCase);

                if (isDirect)
                {
                    // An "Up" Wi-Fi Direct virtual adapter means a group is live on the radio.
                    if (nic.OperationalStatus == OperationalStatus.Up)
                    {
                        foreign = true;
                        foreignName ??= nic.Name;
                    }
                }
                else if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                {
                    adapterFound = true;
                    adapterUp |= nic.OperationalStatus is OperationalStatus.Up or OperationalStatus.Dormant
                                 or OperationalStatus.Down; // Down = radio on, just not associated
                }
            }
        }
        catch { /* enumeration is best effort */ }

        var (channel, band, ssid) = Station();

        var apps = new List<string>();
        foreach (var (process, name) in KnownHolders)
        {
            try
            {
                var procs = Process.GetProcessesByName(process);
                if (procs.Length > 0 && !apps.Contains(name)) apps.Add(name);
                foreach (var p in procs) p.Dispose();
            }
            catch { /* access denied on a system process is fine */ }
        }

        return new WifiPreflight(adapterFound, adapterUp, foreign, foreignName, channel, band, ssid, apps,
                                 foreign ? LastGroupSsid() : null);
    }

    /// <summary>Best effort: other display languages leave these null.</summary>
    private static (int? Channel, string? Band, string? Ssid) Station()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("netsh", "wlan show interfaces")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (proc is null) return (null, null, null);

            var text = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);

            string? Field(string key)
            {
                var m = Regex.Match(text, $@"^\s*{key}\s*:\s*(.+?)\s*$", RegexOptions.Multiline);
                return m.Success ? m.Groups[1].Value : null;
            }

            if (Field("State") is not "connected") return (null, null, null);

            int? channel = int.TryParse(Field("Channel"), out var c) ? c : null;
            return (channel, Field("Band"), Field("SSID"));
        }
        catch
        {
            return (null, null, null);
        }
    }

    /// <summary>The newest Wi-Fi Direct network in the Windows event log.</summary>
    private static string? LastGroupSsid()
    {
        try
        {
            var query = new EventLogQuery("Microsoft-Windows-WLAN-AutoConfig/Operational",
                PathType.LogName, "*[System[(EventID=8006)]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            using var record = reader.ReadEvent();
            if (record is null) return null;

            var m = Regex.Match(record.FormatDescription() ?? string.Empty, @"SSID:\s*(\S+)");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }
}
