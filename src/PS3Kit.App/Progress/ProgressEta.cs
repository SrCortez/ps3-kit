using System.Globalization;

namespace PS3Kit.App.Progress;

/// <summary>
/// Estimates the time left of a job from the reports of how much is done. The speed is a time-weighted moving average
/// (<c>alpha = 1 - exp(-dt / tau)</c>, tau = 4 s), so it does not depend on how often the reports come. Reports closer than
/// 0.25 s to the last sample are folded into the next one (reports handled in a burst would give huge speeds). Nothing is
/// promised until the job has run for <see cref="MinElapsed"/> and the smoothed speed has been stable: it moved less than
/// <see cref="StableWithin"/> (25 %) over the last <see cref="StableWindow"/> (2 s).
/// </summary>
public sealed class ProgressEta(Func<TimeSpan> clock)
{
    /// <summary>Time constant of the average, in seconds.</summary>
    internal const double Tau = 4.0;

    /// <summary>Samples closer than this to the previous one wait for the next report.</summary>
    internal const double MinSample = 0.25;

    /// <summary>Largest relative spread of the smoothed speed over <see cref="StableWindow"/> that still counts as stable.</summary>
    internal const double StableWithin = 0.25;

    internal static readonly TimeSpan StableWindow = TimeSpan.FromSeconds(2);

    /// <summary>How long a job must have run before <see cref="Remaining"/> says anything.</summary>
    internal static readonly TimeSpan MinElapsed = TimeSpan.FromSeconds(3);

    /// <summary>Longest time <see cref="RemainingFor"/> will promise.</summary>
    internal static readonly TimeSpan MaxPromise = TimeSpan.FromDays(30);

    private bool _started;
    private TimeSpan _first;
    private TimeSpan _lastAt;
    private long _lastDone;
    private long _done;
    private long _total;
    private double? _speed;
    private readonly List<(TimeSpan At, double Speed)> _history = new();

    /// <summary>Says how much is done of how much. A count that goes back is taken as a restart of the measuring.</summary>
    public void Report(long done, long total)
    {
        var now = clock();
        _done = done;
        _total = total;
        if (!_started)
        {
            _started = true;
            _first = now;
            _lastAt = now;
            _lastDone = done;
            return;
        }
        if (done < _lastDone)
        {
            _lastAt = now;
            _lastDone = done;
            _first = now;   // measuring starts over, and so does the wait before the first promise
            _speed = null;
            _history.Clear();
            return;
        }
        var seconds = (now - _lastAt).TotalSeconds;
        if (seconds < MinSample) return;   // folded into the next sample
        var sample = (done - _lastDone) / seconds;
        var alpha = 1 - Math.Exp(-seconds / Tau);
        _speed = _speed is { } old ? old + alpha * (sample - old) : sample;
        _lastAt = now;
        _lastDone = done;
        _history.Add((now, _speed.Value));
        // The sample before this one always stays: with reports further apart than the window, one speed alone would pass
        // for a stable one.
        while (_history.Count > 2 && now - _history[0].At > StableWindow) _history.RemoveAt(0);
    }

    /// <summary>Units per second, smoothed; null until a speed was measured.</summary>
    public double? BytesPerSecond => _speed is > 0 ? _speed : null;

    private bool IsStable
    {
        get
        {
            if (_history.Count < 2) return false;
            var max = _history.Max(h => h.Speed);
            var min = _history.Min(h => h.Speed);
            return max > 0 && (max - min) / max < StableWithin;
        }
    }

    /// <summary>Time left; null before 3 s of work, without a stable speed, or without a total.</summary>
    public TimeSpan? Remaining => _total <= 0 ? null : RemainingFor(_total - _done);

    /// <summary>Time to do <paramref name="left"/> more units at the measured speed; null under the same conditions as <see cref="Remaining"/>.</summary>
    public TimeSpan? RemainingFor(long left)
    {
        if (!_started || clock() - _first < MinElapsed) return null;
        if (BytesPerSecond is not { } speed || !IsStable) return null;
        // A send that stalls lets the smoothed speed decay towards zero; the division then passes what a TimeSpan holds
        // (seen in the error record of 12/12/2026). Past a month there is nothing useful to promise.
        var seconds = Math.Max(0, left) / speed;
        return seconds > MaxPromise.TotalSeconds ? null : TimeSpan.FromSeconds(seconds);
    }

    /// <summary>"cerca de 40 s", "cerca de 2 min", "cerca de 1 h 5 min"; empty when unknown.</summary>
    public static string Text(TimeSpan? remaining)
    {
        if (remaining is not { } time) return "";
        var seconds = Math.Max(1, (int)Math.Round(time.TotalSeconds));
        if (seconds < 60) return string.Format(CultureInfo.InvariantCulture, Strings.Progress_AboutSeconds, seconds);
        var minutes = (int)Math.Round(seconds / 60.0);
        if (minutes < 60) return string.Format(CultureInfo.InvariantCulture, Strings.Progress_AboutMinutes, minutes);
        return string.Format(CultureInfo.InvariantCulture, Strings.Progress_AboutHours, minutes / 60, minutes % 60);
    }
}
