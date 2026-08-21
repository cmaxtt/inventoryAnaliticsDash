using InventoryDashboard.Domain;

namespace InventoryDashboard.Tests;

public class CurrencyRulesTests
{
    [Theory]
    [InlineData("USD", "USD")]
    [InlineData("usd", "USD")]
    [InlineData("  gbp  ", "GBP")]
    [InlineData("ttd", "TTD")]
    public void Normalize_ValidThreeLetterCode_IsUppercased(string input, string expected)
    {
        Assert.Equal(expected, CurrencyRules.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("US")]      // too short
    [InlineData("USDT")]    // too long
    [InlineData("US1")]     // contains digit
    [InlineData("U$D")]     // contains symbol
    public void Normalize_InvalidCode_FallsBackToUsd(string? input)
    {
        Assert.Equal("USD", CurrencyRules.Normalize(input));
    }

    [Fact]
    public void Normalize_InvalidCode_UsesProvidedFallback()
    {
        Assert.Equal("TTD", CurrencyRules.Normalize("x", fallback: "TTD"));
    }
}
