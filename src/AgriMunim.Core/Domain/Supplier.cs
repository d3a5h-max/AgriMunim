namespace AgriMunim.Core.Domain;

/// <summary>A firm the shop buys stock from (Spec §7.1).</summary>
public sealed class Supplier
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ContactPerson { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string Gstin { get; set; } = string.Empty;
    public string AddressLine { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public int StateCode { get; set; } = 27;
    public string Notes { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}
