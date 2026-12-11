using System.Diagnostics;
using System.IO;

namespace AgriMunim.Desktop.Services;

/// <summary>
/// Keeps the folder that holds agrimunim.db readable only by the Windows account that runs the app,
/// SYSTEM and built-in Administrators, so another Windows login on a shared shop PC cannot open the file.
/// </summary>
public static class DataFolderSecurity
{
    private const string SystemSid = "*S-1-5-18";
    private const string AdministratorsSid = "*S-1-5-32-544";

    public static bool RestrictToCurrentUser(string folder)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return false;

        var user = Environment.UserName;
        if (string.IsNullOrWhiteSpace(user)) return false;
        var account = string.IsNullOrWhiteSpace(Environment.UserDomainName)
            ? user
            : $"{Environment.UserDomainName}\\{user}";

        var arguments = string.Join(
            ' ',
            Quote(folder),
            "/inheritance:r",
            "/grant:r", Quote($"{account}:(OI)(CI)F"),
            "/grant:r", Quote($"{SystemSid}:(OI)(CI)F"),
            "/grant:r", Quote($"{AdministratorsSid}:(OI)(CI)F"));

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "icacls.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (process is null) return false;

            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit(5000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "")}\"";
}
