namespace InventoryDashboard.Domain;

/// <summary>Currency-code normalization for reporting labels.</summary>
public static class CurrencyRules
{
    /// <summary>
    /// Normalizes a configured currency code to a valid ISO 4217 code. Returns
    /// <paramref name="fallback"/> when the value is missing or is not exactly three letters.
    /// </summary>
    public static string Normalize(string? value, string fallback = "USD")
    {
        var currency = value?.Trim().ToUpperInvariant();
        return currency is { Length: 3 } && currency.All(char.IsLetter) ? currency : fallback;
    }
}
