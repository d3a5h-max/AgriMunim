namespace AgriMunim.Core.Domain;

/// <summary>
/// A farmer or walk-in buyer. Credit limits are deliberately absent: the PRD excludes them from
/// version 1, and outstanding balances come from invoices and payments, not a stored field.
/// </summary>
public sealed class Customer
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string Village { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
}
