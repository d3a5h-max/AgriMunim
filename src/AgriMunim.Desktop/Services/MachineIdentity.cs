using System.Diagnostics;
using Microsoft.Win32;

namespace AgriMunim.Desktop.Services;

/// <summary>
/// The stable seed the license is bound to: the Windows Machine GUID, which every PC has.
/// Falling back to the machine name only if the registry cannot be read.
/// </summary>
internal static class MachineIdentity
{
    public static string Seed()
    {
        var guid = ReadMachineGuid();
        return string.IsNullOrWhiteSpace(guid) ? Environment.MachineName : guid;
    }

    private static string? ReadMachineGuid()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid") as string;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            return null;
        }
    }
}
