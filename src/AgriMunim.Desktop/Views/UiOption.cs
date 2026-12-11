namespace AgriMunim.Desktop.Views;

/// <summary>A localized label paired with the value a picker feeds into a repository call.</summary>
public sealed class UiOption
{
    public string Text { get; init; } = string.Empty;
    public object? Value { get; init; }
}
