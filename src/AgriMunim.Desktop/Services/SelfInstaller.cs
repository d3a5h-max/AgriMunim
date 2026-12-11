using System.Diagnostics;
using System.IO;

namespace AgriMunim.Desktop.Services;

/// <summary>
/// The shipped file is one exe that installs itself on first run: it copies itself into the
/// user's Programs folder, makes shortcuts and starts the installed copy from there.
/// Only the single-file build does this; a folder build (with AgriMunim.dll beside the exe) runs in place.
/// </summary>
internal static class SelfInstaller
{
    private static readonly string CustomDir = Environment.GetEnvironmentVariable("AGRIMUNIM_INSTALL_DIR") ?? string.Empty;

    public static string InstallDir { get; } = CustomDir.Length > 0
        ? CustomDir
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "AgriMunim");

    /// <summary>True when the app was just installed elsewhere and the copy there is starting.</summary>
    public static bool TryInstallAndRelaunch()
    {
        try
        {
            var source = Environment.ProcessPath;
            if (string.IsNullOrEmpty(source) || !source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return false;

            var sourceDir = Path.GetDirectoryName(source)!;
            if (File.Exists(Path.Combine(sourceDir, "AgriMunim.dll")))
                return false;

            var target = Path.Combine(InstallDir, "AgriMunim.exe");
            if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                return false;

            Directory.CreateDirectory(InstallDir);
            if (NeedsCopy(source, target))
                File.Copy(source, target, overwrite: true);

            CreateShortcuts(target);
            WriteUninstaller(target);
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return false;
        }
    }

    private static bool NeedsCopy(string source, string target)
    {
        if (!File.Exists(target)) return true;
        var sourceVersion = FileVersionInfo.GetVersionInfo(source).ProductVersion ?? string.Empty;
        var targetVersion = FileVersionInfo.GetVersionInfo(target).ProductVersion ?? string.Empty;
        return !string.Equals(sourceVersion, targetVersion, StringComparison.Ordinal);
    }

    private static void CreateShortcuts(string exe)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                     Environment.GetFolderPath(Environment.SpecialFolder.Programs)
                 })
        {
            try
            {
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(Path.Combine(folder, "AgriMunim.lnk"));
                shortcut.TargetPath = exe;
                shortcut.WorkingDirectory = InstallDir;
                shortcut.IconLocation = exe;
                shortcut.Description = "AgriMunim - billing and inventory";
                shortcut.Save();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
    }

    private static void WriteUninstaller(string exe)
    {
        try
        {
            var script = Path.Combine(InstallDir, "uninstall.ps1");
            File.WriteAllText(script, UninstallScript);

            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AgriMunim");
            if (key is null) return;

            key.SetValue("DisplayName", "AgriMunim");
            key.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "1.0.0");
            key.SetValue("Publisher", "AgriMunim");
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("DisplayIcon", exe);
            key.SetValue("UninstallString", $"powershell -NoProfile -ExecutionPolicy Bypass -File \"{script}\"");
            key.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }

    // Runs by hand or from Settings > Apps. Shop data in AppPaths.DataFolder is left alone.
    private const string UninstallScript = """
        $ErrorActionPreference = 'SilentlyContinue'
        Get-Process AgriMunim | Stop-Process -Force
        $here = Split-Path -Parent $MyInvocation.MyCommand.Path
        Remove-Item (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'AgriMunim.lnk') -Force
        Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'AgriMunim.lnk') -Force
        Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AgriMunim' -Recurse -Force
        for ($i = 0; $i -lt 6; $i++) {
            Get-Process AgriMunim | Stop-Process -Force
            Start-Sleep -Seconds 2
            Remove-Item $here -Recurse -Force -ErrorAction SilentlyContinue
            if (-not (Test-Path $here)) { break }
        }
        """;
}
