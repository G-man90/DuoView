using Windows.Devices.WiFiDirect;
using Windows.Security.Credentials;

namespace DuoView.Network;

internal enum SoftApState { Stopped, Starting, Running, Failed }

/// <summary>
/// A temporary Wi-Fi network made with Wi-Fi Direct in legacy mode, which iPads
/// can join like any other. Windows' own Mobile Hotspot needs internet to share.
/// </summary>
internal sealed class SoftApHost : IDisposable
{
    private const string MobileDevicesSettings = "ms-settings:mobile-devices";
    private const string WifiSettings = "ms-settings:network-wifi";
    private const string HotspotSettings = "ms-settings:network-mobilehotspot";

    private readonly object _gate = new();
    private WiFiDirectAdvertisementPublisher? _publisher;
    private WiFiDirectConnectionListener? _listener;
    private readonly List<WiFiDirectDevice> _peers = new();
    private WifiPreflight? _preflight;
    private int _generation;
    private bool _retried;

    public SoftApState State { get; private set; } = SoftApState.Stopped;
    public string? Ssid { get; private set; }
    public string? Passphrase { get; private set; }

    /// <summary>Short, user-facing reason for a failure.</summary>
    public string? Error { get; private set; }

    /// <summary>A settings page that resolves the failure, when there is one.</summary>
    public string? FixUri { get; private set; }

    /// <summary>Button text for <see cref="FixUri"/>.</summary>
    public string? FixLabel { get; private set; }

    /// <summary>Whether a device has joined.</summary>
    public bool HasDevices { get { lock (_gate) return _peers.Count > 0; } }

    public event Action? Changed;

    public void Start(string ssid, string passphrase) => _ = StartAsync(ssid, passphrase);

    private async Task StartAsync(string ssid, string passphrase)
    {
        var hadPublisher = _publisher is not null;
        Stop();

        int generation;
        lock (_gate) generation = ++_generation;

        Ssid = ssid;
        Passphrase = passphrase;
        Error = null;
        FixUri = null;
        FixLabel = null;
        _retried = false;
        State = SoftApState.Starting;
        Changed?.Invoke();

        // Our previous network takes a moment to go away.
        if (hadPublisher) await Task.Delay(1500);

        _preflight = await Task.Run(WifiPreflight.Capture);
        if (generation != _generation) return; // stopped or restarted meanwhile

        Publish(generation);
    }

    private void Publish(int generation)
    {
        try
        {
            var publisher = new WiFiDirectAdvertisementPublisher();

            // Legacy AP mode is only permitted on an autonomous group owner.
            publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;

            var legacy = publisher.Advertisement.LegacySettings;
            legacy.IsEnabled = true;
            legacy.Ssid = Ssid;
            legacy.Passphrase = new PasswordCredential { Password = Passphrase };

            publisher.StatusChanged += (sender, args) => OnStatusChanged(generation, sender, args);

            // Windows drops a device after two minutes unless its request is accepted.
            var listener = new WiFiDirectConnectionListener();
            listener.ConnectionRequested += (sender, args) => { _ = AcceptAsync(generation, args); };

            lock (_gate)
            {
                if (generation != _generation) return;
                _publisher = publisher;
                _listener = listener;
            }

            publisher.Start();
        }
        catch (Exception)
        {
            Fail(
                "Wi-Fi Direct could not be started on this machine. " +
                "The adapter may not support acting as an access point.",
                null, null);
        }
    }

    private void OnStatusChanged(int generation, WiFiDirectAdvertisementPublisher sender,
                                 WiFiDirectAdvertisementPublisherStatusChangedEventArgs args)
    {
        if (generation != _generation) return; // a publisher we already let go of

        switch (args.Status)
        {
            case WiFiDirectAdvertisementPublisherStatus.Started:
                State = SoftApState.Running;
                Error = null;
                        FixUri = null;
                FixLabel = null;
                break;

            case WiFiDirectAdvertisementPublisherStatus.Aborted:
                // Retry once if nothing else seems to be using the adapter.
                if (!_retried && _preflight is { ForeignGroupActive: false }
                              && args.Error != WiFiDirectError.RadioNotAvailable)
                {
                    _retried = true;
                    lock (_gate) { _publisher = null; _listener = null; }
                    _ = Task.Delay(1500).ContinueWith(_ =>
                    {
                        if (generation == _generation) Publish(generation);
                    });
                    return;
                }

                var (message, fixUri, fixLabel) = DescribeAbort(args.Error, _preflight);
                Fail(message, fixUri, fixLabel);
                return;

            case WiFiDirectAdvertisementPublisherStatus.Stopped:
                State = SoftApState.Stopped;
                break;
        }

        Changed?.Invoke();
    }

    private async Task AcceptAsync(int generation, WiFiDirectConnectionRequestedEventArgs args)
    {
        WiFiDirectConnectionRequest? request = null;
        try
        {
            request = args.GetConnectionRequest();
            var device = await WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id);
            if (device is null) return;

            lock (_gate)
            {
                if (generation != _generation) { device.Dispose(); return; }
                _peers.Add(device);
            }
            Changed?.Invoke();

            device.ConnectionStatusChanged += (sender, _) =>
            {
                if (sender.ConnectionStatus != WiFiDirectConnectionStatus.Disconnected) return;
                lock (_gate) _peers.Remove(sender);
                sender.Dispose();
                Changed?.Invoke();
            };
        }
        catch
        {
            // The device left again before we got to it. It will ask again on rejoin.
        }
        finally
        {
            request?.Dispose();
        }
    }

    private void Fail(string message, string? fixUri, string? fixLabel)
    {
        State = SoftApState.Failed;
        Error = message;
        FixUri = fixUri;
        FixLabel = fixLabel;
        Changed?.Invoke();
    }

    /// <summary>Windows rarely gives a reason, so this relies on the preflight check.</summary>
    private static (string Message, string? FixUri, string? FixLabel) DescribeAbort(
        WiFiDirectError error, WifiPreflight? pre)
    {
        if (error == WiFiDirectError.RadioNotAvailable || pre is { WifiAdapterFound: true, WifiAdapterUp: false })
            return ("The Wi-Fi radio is off, in airplane mode, or blocked by a hardware switch. " +
                    "Turn Wi-Fi on and try again - it doesn't need to be connected to anything.",
                    WifiSettings, "Open Wi-Fi settings");

        if (pre is { ForeignGroupActive: true })
        {
            var (detail, button, uri) = pre.SlotHolderFix();
            return (detail, uri, button);
        }

        if (pre is { StationOnDfsChannel: true })
            return ($"This PC is connected to \"{pre.StationSsid}\" on 5 GHz channel {pre.StationChannel}, " +
                    "a radar (DFS) channel the hotspot is not allowed to use. Disconnect from that " +
                    "network, or join its 2.4 GHz band, and try again.",
                    WifiSettings, "Open Wi-Fi settings");

        if (error == WiFiDirectError.ResourceInUse)
            return ("Something else is already using this adapter's Wi-Fi Direct channel. Check, in order: " +
                    "Mobile Hotspot, Mobile devices / Phone Link, \"Projecting to this PC\", Nearby sharing, " +
                    "and any active Miracast or wireless display session.",
                    HotspotSettings, "Open Mobile hotspot settings");

        return ("Windows refused to start the Wi-Fi network without giving a reason. This is almost " +
                "always another feature holding Wi-Fi Direct: Mobile Hotspot, Mobile devices / Phone Link, " +
                "\"Projecting to this PC\" or Nearby sharing. Turn those off, or disconnect from Wi-Fi, " +
                "and try again.",
                MobileDevicesSettings, "Open Mobile devices settings");
    }

    public void Stop()
    {
        WiFiDirectAdvertisementPublisher? publisher;
        List<WiFiDirectDevice> peers;
        lock (_gate)
        {
            _generation++; // orphans any pending retry and any late status callback
            publisher = _publisher;
            _publisher = null;
            _listener = null;
            peers = new List<WiFiDirectDevice>(_peers);
            _peers.Clear();
        }

        foreach (var peer in peers)
        {
            try { peer.Dispose(); } catch { }
        }

        var wasActive = State is SoftApState.Running or SoftApState.Starting;

        if (publisher is not null)
        {
            try { publisher.Stop(); }
            catch { /* adapter may already be gone; nothing useful to do */ }
        }

        if (publisher is null && !wasActive) return;

        State = SoftApState.Stopped;
        Changed?.Invoke();
    }

    public void Dispose() => Stop();
}
