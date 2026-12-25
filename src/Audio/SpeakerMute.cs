using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DuoView.Audio;

/// <summary>
/// Keeps speakers muted until disposed. A note on disk lets the next start unmute them
/// if DuoView was killed, so the laptop is never left silent.
/// </summary>
internal sealed class SpeakerMute : IDisposable
{
    private static readonly string Note = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuoView", "muted.txt");

    private readonly MMDevice _speakers;
    private volatile bool _unmuted;
    private bool _restore;

    public SpeakerMute(MMDevice speakers)
    {
        _speakers = speakers;
        _unmuted = !speakers.AudioEndpointVolume.Mute;
        speakers.AudioEndpointVolume.OnVolumeNotification += OnVolumeChanged;
        Hold();
    }

    /// <summary>Mutes again if something unmuted the speakers, as Windows does when the volume goes up.</summary>
    public void Hold()
    {
        if (!_unmuted) return;
        _unmuted = false;
        if (!_restore)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Note)!);
            File.WriteAllText(Note, _speakers.ID);
            _restore = true;
        }
        _speakers.AudioEndpointVolume.Mute = true;
    }

    private void OnVolumeChanged(AudioVolumeNotificationData change)
    {
        // Windows forbids changing the volume from inside this callback.
        if (!change.Muted) _unmuted = true;
    }

    public static void Recover()
    {
        try
        {
            if (!File.Exists(Note)) return;
            using var devices = new MMDeviceEnumerator();
            using var speakers = devices.GetDevice(File.ReadAllText(Note));
            speakers.AudioEndpointVolume.Mute = false;
            File.Delete(Note);
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException)
        {
            // The speakers are unplugged. Try again next time.
        }
    }

    public void Dispose()
    {
        try
        {
            _speakers.AudioEndpointVolume.OnVolumeNotification -= OnVolumeChanged;
            if (!_restore) return;
            _speakers.AudioEndpointVolume.Mute = false;
            File.Delete(Note);
        }
        catch (Exception ex) when (ex is COMException or IOException)
        {
            // Unplugged while muted. The note stays, so Recover unmutes it later.
        }
    }
}
