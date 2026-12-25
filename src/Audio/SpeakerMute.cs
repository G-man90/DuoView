using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DuoView.Audio;

/// <summary>
/// Mutes speakers until disposed. A note on disk lets the next start unmute them
/// if DuoView was killed, so the laptop is never left silent.
/// </summary>
internal sealed class SpeakerMute : IDisposable
{
    private static readonly string Note = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuoView", "muted.txt");

    private readonly MMDevice? _speakers;

    private SpeakerMute(MMDevice? speakers) => _speakers = speakers;

    public static SpeakerMute Apply(MMDevice speakers)
    {
        if (speakers.AudioEndpointVolume.Mute) return new SpeakerMute(null);

        Directory.CreateDirectory(Path.GetDirectoryName(Note)!);
        File.WriteAllText(Note, speakers.ID);
        speakers.AudioEndpointVolume.Mute = true;
        return new SpeakerMute(speakers);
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
        if (_speakers is null) return;
        try
        {
            _speakers.AudioEndpointVolume.Mute = false;
            File.Delete(Note);
        }
        catch (Exception ex) when (ex is COMException or IOException)
        {
            // Unplugged while muted. The note stays, so Recover unmutes it later.
        }
    }
}
