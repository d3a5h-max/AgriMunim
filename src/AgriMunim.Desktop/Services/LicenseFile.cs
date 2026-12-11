using System.IO;

namespace AgriMunim.Desktop.Services;

/// <summary>
/// Stores the activation key in %LOCALAPPDATA%\AgriMunim\license.dat and re-checks it against
/// the current machine on every start, so a copied license file is worthless elsewhere.
/// </summary>
internal static class LicenseFile
{
    private static string PathFile => AppPaths.LicenseFile;

    public static bool IsLicensedFor(string machineId)
    {
        try
        {
            if (!File.Exists(PathFile)) return false;
            var machine = string.Empty;
            var key = string.Empty;
            foreach (var line in File.ReadLines(PathFile))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0) continue;
                var name = line[..separator].Trim();
                if (name == "machine_id") machine = line[(separator + 1)..].Trim();
                else if (name == "key") key = line[(separator + 1)..].Trim();
            }

            return machine == machineId && AgriMunim.Core.Security.License.IsValid(machineId, key);
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static void Save(string machineId, string key)
    {
        Directory.CreateDirectory(AppPaths.DataFolder);
        File.WriteAllLines(PathFile, new[]
        {
            $"machine_id={machineId}",
            $"key={key}",
            $"saved={DateTimeOffset.UtcNow:O}"
        });
    }
}
