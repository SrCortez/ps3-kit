using System.Globalization;
using System.Text;

namespace PS3Kit.App.Errors;

/// <summary>One part of the queue, as it ended: what the send record keeps.</summary>
/// <param name="SendSeconds">Null when the part never started to be sent.</param>
/// <param name="BytesPerSecond">Average of the send, counting only what went out in this run.</param>
/// <param name="InstallSeconds">Null for a part that is not installed (theme, ISO) or never got there.</param>
public sealed record SendLogEntry(string FileName, long SizeBytes, double? SendSeconds, double? BytesPerSecond, double? InstallSeconds, string Result);

/// <summary>
/// The send record: <c>envios.log</c> beside the error record, one line per part with the measured times and speed. It is what
/// lets a slow send be told from a slow install afterwards. Like the error record, writing it never throws.
/// </summary>
public sealed class SendLog(string folder)
{
    private const long MaxBytes = 1_048_576;
    private const string FileName = "envios.log";
    private const string OldFileName = "envios.1.log";
    private static readonly object Gate = new();
    private static readonly Lazy<SendLog> DefaultLog = new(() => new SendLog(AppPaths.LogDir));
    private static SendLog? _override;

    public static SendLog Default => _override ?? DefaultLog.Value;

    /// <summary>The demo and the tests point the shared record at a folder of their own.</summary>
    internal static void UseFolder(string folder) => _override = new SendLog(folder);

    public string Path => System.IO.Path.Combine(folder, FileName);

    public static string Line(DateTimeOffset when, SendLogEntry e)
    {
        var inv = CultureInfo.InvariantCulture;
        var send = e.SendSeconds is { } s
            ? string.Format(inv, "envio {0:0} s", s) + (e.BytesPerSecond is > 0 ? string.Format(inv, " ({0:0.00} MB/s)", e.BytesPerSecond / 1048576.0) : "")
            : "envio -";
        var install = e.InstallSeconds is { } i ? string.Format(inv, "instalacao {0:0} s", i) : "instalacao -";
        return string.Join(" | ", when.ToString("yyyy-MM-dd'T'HH:mm:sszzz", inv), e.FileName, string.Format(inv, "{0:0.0} MB", e.SizeBytes / 1048576.0), send, install, e.Result);
    }

    public void Write(SendLogEntry entry)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(folder);
                if (File.Exists(Path) && new FileInfo(Path).Length > MaxBytes) File.Move(Path, System.IO.Path.Combine(folder, OldFileName), overwrite: true);
                File.AppendAllText(Path, Line(DateTimeOffset.Now, entry) + Environment.NewLine, new UTF8Encoding(false));
            }
        }
        catch (Exception)
        {
            // Deliberately swallowed: a record that cannot be written must not stop the queue.
        }
    }
}
