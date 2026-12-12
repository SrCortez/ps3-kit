namespace PS3Kit.App;

/// <summary>Where the program keeps its own files: %LOCALAPPDATA%\PS3Kit.</summary>
public static class AppPaths
{
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PS3Kit");

    /// <summary>The error record folder (<c>erros.log</c>).</summary>
    public static string LogDir => Path.Combine(DataDir, "log");

    /// <summary>What this program sent to the PS3: the only files it may ever delete there.</summary>
    public static string SentRegistry => Path.Combine(DataDir, "enviados.json");

    /// <summary>Settings kept between runs (the last PS3 address).</summary>
    public static string Config => Path.Combine(DataDir, "config.json");
}
