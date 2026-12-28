using PS3Kit.App.Errors;

namespace PS3Kit.App.Demo;

/// <summary>The demo's own files, apart from the real ones: made-up sends must never reach the real records.</summary>
public static class DemoFiles
{
    public static string Folder => Path.Combine(Path.GetTempPath(), "PS3Kit-demo");

    /// <summary>
    /// Points the send and error records at the demo's folder and forgets the queue and the sent files of an earlier demo, so
    /// it always opens on the same screens. The settings (the language chosen there) stay.
    /// </summary>
    internal static void Prepare(string folder)
    {
        SendLog.UseFolder(Path.Combine(folder, "log"));
        ErrorLog.UseFolder(Path.Combine(folder, "log"));
        foreach (var name in new[] { "fila.json", "enviados.json", "enviados.origem.json" })
        {
            try { File.Delete(Path.Combine(folder, name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // no folder yet, or another demo is open
        }
    }
}
