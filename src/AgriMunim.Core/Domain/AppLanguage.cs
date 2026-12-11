namespace AgriMunim.Core.Domain;

public enum AppLanguage
{
    English = 1,
    Marathi = 2,
    Hindi = 3
}

public enum BusinessType
{
    Retailer = 1,
    Wholesaler = 2,
    Distributor = 3,
    RetailerAndWholesaler = 4
}

/// <summary>
/// GST registration status decides which document may be issued, not which tax rate applies.
/// </summary>
public enum GstRegistrationType
{
    Unregistered = 1,
    Regular = 2,
    Composition = 3
}

public static class AppLanguageCodes
{
    public static string ToCode(this AppLanguage language) => language switch
    {
        AppLanguage.Marathi => "mr",
        AppLanguage.Hindi => "hi",
        _ => "en"
    };

    public static AppLanguage FromCode(string? code) => code switch
    {
        "mr" => AppLanguage.Marathi,
        "hi" => AppLanguage.Hindi,
        _ => AppLanguage.English
    };
}
