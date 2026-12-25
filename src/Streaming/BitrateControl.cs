using DuoView.Video;

namespace DuoView.Streaming;

/// <summary>
/// Sends less when packets get lost or start to queue, and more again once the network
/// is clear, so a weak network costs sharpness and frames rather than delay.
/// </summary>
internal sealed class BitrateControl(Rate wanted)
{
    private const int MinBitrate = 1_000_000;
    private const double SomeLoss = 0.03, HeavyLoss = 0.1, QueueMs = 80;
    private const int BadBeforeCut = 2, GoodBeforeRaise = 5;

    private readonly Rate _wanted = wanted;
    private int _bitrate = wanted.Bitrate, _bad, _good;
    private double _bestDelay = double.MaxValue;

    /// <summary>Encoders cannot make a frame as small as they like, so a low bitrate needs fewer of them.</summary>
    public Rate Current => new(Math.Min(_wanted.Fps, _bitrate switch
    {
        < 2_000_000 => 15,
        < 4_000_000 => 30,
        _ => 60
    }), _bitrate);

    /// <summary>Takes one second of results: the share of packets lost and the round trip.</summary>
    public void Report(double loss, double delayMs)
    {
        if (!double.IsFinite(loss) || !double.IsFinite(delayMs) || delayMs < 0) return;
        _bestDelay = Math.Min(_bestDelay, delayMs);

        if (loss > SomeLoss || delayMs > _bestDelay + QueueMs)
        {
            _good = 0;
            // Wi-Fi often stumbles for a moment, which is no reason to blur the picture.
            if (++_bad < BadBeforeCut && loss < HeavyLoss) return;
            _bad = 0;
            _bitrate = Math.Max(MinBitrate, (int)(_bitrate * 0.65));
        }
        else
        {
            _bad = 0;
            if (++_good < GoodBeforeRaise) return;
            _good = 0;
            _bitrate = Math.Min(_wanted.Bitrate, (int)(_bitrate * 1.35));
        }
    }
}
