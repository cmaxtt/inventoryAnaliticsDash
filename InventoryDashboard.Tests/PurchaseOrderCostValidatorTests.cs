using InventoryDashboard.Domain;

namespace InventoryDashboard.Tests;

/// <summary>
/// Purchase-order costs come from the page, so the database is the authority. These tests pin the
/// comparison rules that decide whether a workpaper may be saved at the price the operator sees.
/// </summary>
public class PurchaseOrderCostValidatorTests
{
    private static readonly PricedLine Line = new(101, "Amoxicillin 500mg", 12.50m);

    private static Dictionary<int, decimal> Costs(decimal cost) => new() { [101] = cost };

    [Fact]
    public void MatchingCost_IsAccepted()
    {
        Assert.Null(PurchaseOrderCostValidator.Validate(new[] { Line }, Costs(12.50m)));
    }

    [Fact]
    public void RoundingWithinACent_IsAccepted()
    {
        Assert.Null(PurchaseOrderCostValidator.Validate(new[] { Line }, Costs(12.505m)));
    }

    [Fact]
    public void ChangedCost_IsRejectedWithBothValues()
    {
        var problem = PurchaseOrderCostValidator.Validate(new[] { Line }, Costs(13.75m));

        Assert.NotNull(problem);
        Assert.Contains("Amoxicillin 500mg", problem);
        Assert.Contains("12.50", problem);
        Assert.Contains("13.75", problem);
        Assert.Contains("Refresh", problem);
    }

    [Fact]
    public void UnknownProduct_IsRejected()
    {
        var problem = PurchaseOrderCostValidator.Validate(new[] { Line }, new Dictionary<int, decimal>());

        Assert.NotNull(problem);
        Assert.Contains("101", problem);
        Assert.Contains("no longer present", problem);
    }

    [Fact]
    public void ToleranceScalesWithLargeCosts()
    {
        var expensive = new PricedLine(202, "Infusion pump", 1000m);

        Assert.Null(PurchaseOrderCostValidator.Validate(
            new[] { expensive }, new Dictionary<int, decimal> { [202] = 1000.90m }));

        Assert.NotNull(PurchaseOrderCostValidator.Validate(
            new[] { expensive }, new Dictionary<int, decimal> { [202] = 1002m }));
    }

    [Fact]
    public void EmptyOrder_IsAccepted()
    {
        Assert.Null(PurchaseOrderCostValidator.Validate(Array.Empty<PricedLine>(), new Dictionary<int, decimal>()));
    }
}
