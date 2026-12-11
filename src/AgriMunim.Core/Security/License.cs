using System.Security.Cryptography;
using System.Text;

namespace AgriMunim.Core.Security;

/// <summary>
/// Offline activation that ties one copy of AgriMunim to one PC. The setup exe can be copied
/// freely, but the activation key is an HMAC of the machine ID, so it only unlocks the machine
/// it was generated for. Keys are made with tools/keygen.py and checked without any internet.
/// </summary>
public static class License
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int KeyChars = 15;
    private const int GroupSize = 5;

    // Shared between this check and tools/keygen.py. Obfuscating it further would not stop a
    // determined reverse engineer; the goal is that a copied install cannot simply be reused.
    private static readonly byte[] Secret =
    {
        0x5A, 0x17, 0xC2, 0x0E, 0x9B, 0x31, 0xD6, 0xF4,
        0xA8, 0xC0, 0x5E, 0x7B, 0x2D, 0x91, 0xF6, 0x38,
        0xC4, 0xA0, 0x7E, 0x59, 0xD1, 0xB3, 0x6F, 0x82
    };

    /// <summary>Turns a raw machine seed into a readable ID like "9A3F21C7-5B0D4E8F".</summary>
    public static string MachineId(string seed)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed.Trim().ToUpperInvariant()));
        return $"{Convert.ToHexString(hash, 0, 4)}-{Convert.ToHexString(hash, 4, 4)}";
    }

    /// <summary>The activation key for one machine ID, shown as "XXXXX-XXXXX-XXXXX".</summary>
    public static string KeyFor(string machineId)
    {
        var mac = HMACSHA256.HashData(Secret, Encoding.UTF8.GetBytes(NormalizeId(machineId)));
        var bits = 0;
        var buffer = 0UL;
        var chars = new char[KeyChars];
        var written = 0;
        foreach (var b in mac)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5 && written < KeyChars)
            {
                bits -= 5;
                chars[written++] = Alphabet[(int)((buffer >> bits) & 0x1F)];
            }
        }

        return Format(chars);
    }

    /// <summary>Checks a key the owner typed, ignoring case, spaces and dashes.</summary>
    public static bool IsValid(string machineId, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;

        var expected = NormalizeKey(KeyFor(machineId));
        var given = NormalizeKey(key);
        return given.Length == expected.Length &&
               CryptographicOperations.FixedTimeEquals(
                   Encoding.ASCII.GetBytes(given),
                   Encoding.ASCII.GetBytes(expected));
    }

    private static string Format(char[] chars)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < chars.Length; i += GroupSize)
        {
            if (i > 0) builder.Append('-');
            builder.Append(chars, i, Math.Min(GroupSize, chars.Length - i));
        }

        return builder.ToString();
    }

    private static string NormalizeId(string machineId) => machineId.Trim().ToUpperInvariant().Replace("-", string.Empty);

    private static string NormalizeKey(string key)
    {
        var builder = new StringBuilder(key.Length);
        foreach (var c in key.ToUpperInvariant())
        {
            if (c is '-' or ' ') continue;
            builder.Append(c switch
            {
                'O' => '0',
                'I' => '1',
                'L' => '1',
                _ => c
            });
        }

        return builder.ToString();
    }
}
