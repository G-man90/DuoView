using System.Text.Json;
using System.Text.Json.Serialization;
using DuoView.Storage;
using DuoView.Video;

namespace DuoView.Streaming;

internal enum Resolution { LargeText, Balanced, Sharp }

internal enum Quality { Low, Standard, High }

/// <summary>What the user picked in the tray menu, kept between runs.</summary>
internal sealed record StreamSettings(Resolution Resolution, Quality Quality, int Fps)
{
    private const string FileName = "settings.json";

    public static readonly StreamSettings Default = new(Resolution.Balanced, Quality.Standard, 60);

    /// <summary>The most pixels the monitor may have. Its shape follows the viewer's screen.</summary>
    [JsonIgnore]
    public long MaxPixels => Resolution switch
    {
        Resolution.LargeText => 1_000_000,
        Resolution.Sharp => 3_800_000,
        _ => 1_900_000
    };

    /// <summary>A ceiling. A weak network brings it down.</summary>
    [JsonIgnore]
    public Rate MaxRate => new(Fps, Quality switch
    {
        Quality.Low => 4_000_000,
        Quality.High => 16_000_000,
        _ => 8_000_000
    });

    public static StreamSettings Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<StreamSettings>(File.ReadAllText(AppFolder.PathOf(FileName)));
            if (saved is { Fps: 30 or 60 } && Enum.IsDefined(saved.Resolution) && Enum.IsDefined(saved.Quality)) return saved;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return Default;
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(AppFolder.PathOf(FileName), JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
