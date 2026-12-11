using System.IO;

namespace AgriMunim.Desktop.Services;

/// <summary>
/// Where the app keeps its per-user files. Normally %LOCALAPPDATA%\AgriMunim; the
/// AGRIMUNIM_DATA_DIR variable moves it (a different drive, or a test install).
/// </summary>
internal static class AppPaths
{
    private static readonly string Custom = Environment.GetEnvironmentVariable("AGRIMUNIM_DATA_DIR") ?? string.Empty;

    public static string DataFolder { get; } = Custom.Length > 0
        ? Custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgriMunim");

    public static string DatabaseFile => Path.Combine(DataFolder, "agrimunim.db");

    public static string LogsFolder => Path.Combine(DataFolder, "logs");

    public static string LicenseFile => Path.Combine(DataFolder, "license.dat");
}
