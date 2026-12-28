using PS3Kit.Core.Queue;

namespace PS3Kit.App.Progress;

/// <summary>
/// Time left for the whole queue: what is still to send (at the measured send speed) plus the install of every package that
/// has not finished installing. The send speed is measured on a clock that stands still while the PS3 installs, and a
/// resumed send does not count what was already on the PS3. The install pace starts at the figure measured on a real PS3
/// (<see cref="DefaultInstallSecondsPerGb"/>) and is replaced by what this queue measures.
/// </summary>
public sealed class QueueEta
{
    /// <summary>Measured on 11/12/2026: about 14 min for a 3.9 GB part on a stock internal drive.</summary>
    public const double DefaultInstallSecondsPerGb = 215;

    /// <summary>A small package is given as done after 60 s without change, plus the polls around it.</summary>
    public static readonly TimeSpan SmallInstall = TimeSpan.FromSeconds(75);

    private const double Gb = 1024d * 1024 * 1024;

    private sealed class Part(long bytes, bool installs)
    {
        public long Bytes = bytes;
        public bool Installs = installs;
        public long Sent;
        public bool Reported;
        public bool Ended;
        public TimeSpan? InstallStartedAt;
    }

    private readonly Func<TimeSpan> _clock;
    private readonly Part[] _parts;
    private readonly ProgressEta _send;
    private TimeSpan _sendTime;          // time spent sending, up to the last pause
    private TimeSpan? _sendingSince;
    private long _sentNow;               // bytes that really went out in this run
    private double _installSeconds;      // measured installs of large parts
    private long _installBytes;

    public QueueEta(Func<TimeSpan> clock, IReadOnlyList<(long Bytes, bool Installs)> parts)
    {
        _clock = clock;
        _parts = parts.Select(p => new Part(p.Bytes, p.Installs)).ToArray();
        _send = new ProgressEta(() => _sendTime + (_sendingSince is { } s ? _clock() - s : TimeSpan.Zero));
    }

    public void SendStarted(int index)
    {
        if (!Valid(index)) return;
        _sendingSince ??= _clock();
    }

    /// <summary><paramref name="sentOfPart"/> counts from the start of the file, so a resumed send starts above zero.</summary>
    public void SendProgress(int index, long sentOfPart)
    {
        if (!Valid(index)) return;
        var p = _parts[index];
        if (p.Reported && sentOfPart > p.Sent) _sentNow += sentOfPart - p.Sent;
        p.Reported = true;
        p.Sent = Math.Min(p.Bytes, Math.Max(0, sentOfPart));
        _send.Report(_sentNow, _sentNow + BytesToSend);
    }

    public void InstallStarted(int index)
    {
        if (!Valid(index)) return;
        PauseSendClock();
        _parts[index].Sent = _parts[index].Bytes;
        _parts[index].InstallStartedAt = _clock();
    }

    /// <summary>Done, failed or skipped: the part leaves the count. A finished install of a large part teaches the pace.</summary>
    public void PartEnded(int index, bool installed = true)
    {
        if (!Valid(index)) return;
        var p = _parts[index];
        if (p.Ended) return;
        PauseSendClock();
        if (installed && p.InstallStartedAt is { } at && p.Bytes >= InstallMonitor.SmallBytes)
        {
            _installSeconds += (_clock() - at).TotalSeconds;
            _installBytes += p.Bytes;
        }
        p.Ended = true;
    }

    /// <summary>
    /// Null while there is something to send and the send speed is not known yet, and when an install is taking longer than
    /// estimated: nothing says how much longer, and counting it as zero would promise "about 1 s" for minutes.
    /// </summary>
    public TimeSpan? Remaining
    {
        get
        {
            var seconds = 0.0;
            if (BytesToSend > 0)
            {
                if (_send.RemainingFor(BytesToSend) is not { } send) return null;
                seconds += send.TotalSeconds;
            }
            foreach (var p in _parts)
            {
                if (p.Ended || !p.Installs) continue;
                var whole = InstallEstimate(p.Bytes);
                if (p.InstallStartedAt is { } at)
                {
                    whole -= (_clock() - at).TotalSeconds;
                    if (whole <= 0) return null;
                }
                seconds += whole;
            }
            return TimeSpan.FromSeconds(seconds);
        }
    }

    private long BytesToSend => _parts.Where(p => !p.Ended).Sum(p => p.Bytes - p.Sent);

    private double InstallEstimate(long bytes)
    {
        if (bytes < InstallMonitor.SmallBytes) return SmallInstall.TotalSeconds;
        var perByte = _installBytes > 0 ? _installSeconds / _installBytes : DefaultInstallSecondsPerGb / Gb;
        return bytes * perByte;
    }

    private void PauseSendClock()
    {
        if (_sendingSince is not { } since) return;
        _sendTime += _clock() - since;
        _sendingSince = null;
    }

    private bool Valid(int index) => index >= 0 && index < _parts.Length;
}
