using System.Text.RegularExpressions;

namespace AgriMunim.Core.Gst;

public enum GstinCheck
{
    Valid = 0,
    WrongLength = 1,
    WrongFormat = 2,
    WrongChecksum = 3
}

/// <summary>
/// Checks a GSTIN's shape and check digit. A valid format is not proof of registration
/// (Business Rules 5 §6), so callers must treat the result as a format check only.
/// </summary>
public static partial class Gstin
{
    public const int Length = 15;
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")]
    private static partial Regex Shape();

    public static GstinCheck Validate(string? gstin)
    {
        var value = (gstin ?? string.Empty).Trim().ToUpperInvariant();
        if (value.Length != Length) return GstinCheck.WrongLength;
        if (!Shape().IsMatch(value)) return GstinCheck.WrongFormat;
        return value[14] == CheckDigit(value[..14]) ? GstinCheck.Valid : GstinCheck.WrongChecksum;
    }

    public static int StateCodeOf(string gstin) => int.Parse(gstin[..2]);

    public static char CheckDigit(string first14)
    {
        var sum = 0;
        for (var i = 0; i < first14.Length; i++)
        {
            var value = Alphabet.IndexOf(first14[i]);
            if (value < 0) throw new ArgumentException("GSTIN contains an invalid character.", nameof(first14));
            var product = value * (i % 2 == 0 ? 1 : 2);
            sum += product / 36 + product % 36;
        }
        return Alphabet[(36 - sum % 36) % 36];
    }
}
