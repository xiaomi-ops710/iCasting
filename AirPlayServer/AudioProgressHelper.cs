using System;

namespace AirPlayServer;

internal readonly record struct AudioProgressState(double ElapsedSeconds, double DurationSeconds, double Ratio);

// AirPlay の RTP progress ("start/curr/end") を安全に検証・変換する純粋ヘルパー。
// end <= start やラップアラウンド等の不正値は null を返し、UI 側で非表示にフォールバックさせる。
internal static class AudioProgressHelper
{
    public static AudioProgressState? TryParse(uint start, uint curr, uint end, int sampleRate)
    {
        if (start == 0 && curr == 0 && end == 0)
        {
            return null;
        }
        if (end == start)
        {
            return null;
        }

        int rate = sampleRate >= 8000 && sampleRate <= 192000 ? sampleRate : 44100;
        uint durationSamples = unchecked(end - start);
        uint maxDurationSamples = (uint)(24L * 3600L * rate);
        if (durationSamples == 0 || durationSamples > maxDurationSamples)
        {
            // end < start によるラップアラウンド、または 24 時間超の異常値。
            return null;
        }

        uint elapsedSamples = unchecked(curr - start);
        uint maxElapsedSamples = durationSamples + (uint)(5L * rate);
        if (elapsedSamples > maxElapsedSamples)
        {
            // curr < start によるラップアラウンド、または曲長を大きく超えた異常値。
            return null;
        }

        double durationSec = durationSamples / (double)rate;
        double elapsedSec = Math.Clamp(elapsedSamples / (double)rate, 0.0, durationSec);
        double ratio = Math.Clamp(elapsedSec / durationSec, 0.0, 1.0);
        return new AudioProgressState(elapsedSec, durationSec, ratio);
    }

    public static string FormatTime(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }
        TimeSpan ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1.0
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes}:{ts.Seconds:00}";
    }
}
