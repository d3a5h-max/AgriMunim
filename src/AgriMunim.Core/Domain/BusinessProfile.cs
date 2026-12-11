namespace AgriMunim.Core.Domain;

/// <summary>
/// The single business record the shop sets up on first launch. One shop, one profile.
/// </summary>
public sealed class BusinessProfile
{
    public string ShopName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string AddressLine1 { get; set; } = string.Empty;
    public string? AddressLine2 { get; set; }
    public string City { get; set; } = string.Empty;
    public int StateCode { get; set; } = 27;
    public string PinCode { get; set; } = string.Empty;
    public string MobileNumber { get; set; } = string.Empty;
    public string? AlternateMobileNumber { get; set; }
    public string? Email { get; set; }
    public string? Gstin { get; set; }
    public GstRegistrationType GstRegistrationType { get; set; } = GstRegistrationType.Unregistered;
    public BusinessType BusinessType { get; set; } = BusinessType.Retailer;
    public AppLanguage Language { get; set; } = AppLanguage.English;
    public AppLanguage InvoiceLanguage { get; set; } = AppLanguage.English;
    public string InvoicePrefix { get; set; } = "INV";
    public string PaperSize { get; set; } = "A4";
    public string FinancialYear { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public bool IsComplete => !string.IsNullOrWhiteSpace(ShopName)
                              && !string.IsNullOrWhiteSpace(OwnerName)
                              && !string.IsNullOrWhiteSpace(MobileNumber);

    /// <summary>Reasons the details cannot go on a GST invoice; empty when they are usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(ShopName)) problems.Add("Shop name is required.");
        if (string.IsNullOrWhiteSpace(OwnerName)) problems.Add("Owner name is required.");

        if (MobileNumber.Length != 10 || !MobileNumber.All(char.IsAsciiDigit))
            problems.Add("Mobile number must be 10 digits.");

        if (PinCode.Length > 0 && (PinCode.Length != 6 || !PinCode.All(char.IsAsciiDigit)))
            problems.Add("PIN code must be 6 digits.");

        if (!string.IsNullOrWhiteSpace(Gstin) &&
            AgriMunim.Core.Gst.Gstin.Validate(Gstin.Trim().ToUpperInvariant()) != AgriMunim.Core.Gst.GstinCheck.Valid)
            problems.Add("The GSTIN is not valid.");

        if (string.IsNullOrWhiteSpace(InvoicePrefix)) problems.Add("Invoice prefix is required.");

        return problems;
    }
}
