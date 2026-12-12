using System.Globalization;

namespace PS3Kit.App;

/// <summary>Sizes and speeds as Brazilian users read them ("2,5 GB", "12,5 MB/s"). GB and MB are 1024-based, like Windows Explorer.</summary>
public static class Format
{
    private const double Mib = 1024.0 * 1024;
    private const double Gib = Mib * 1024;

    /// <summary>
    /// The culture for numbers, dates and <c>string.Format</c> all over the program. The name is from when the program was
    /// Portuguese only: it now follows the language of the interface (Brazilian Portuguese unless English was chosen).
    /// </summary>
    public static CultureInfo PtBr => Language.Culture;

    public static string Speed(double bytesPerSecond) => (bytesPerSecond / Mib).ToString("0.0", PtBr) + " MB/s";

    public static string Size(long bytes) =>
        bytes >= Gib ? (bytes / Gib).ToString("0.0", PtBr) + " GB"
        : bytes >= Mib ? (bytes / Mib).ToString("0", PtBr) + " MB"
        // Below 1 MB "0 MB" would look like an empty file: a cover, a theme and a save are all this small.
        : bytes > 0 ? Math.Max(1, (long)Math.Round(bytes / 1024.0)).ToString("0", PtBr) + " KB"
        : "0 KB";
}
