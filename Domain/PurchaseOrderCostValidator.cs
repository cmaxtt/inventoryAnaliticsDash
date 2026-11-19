namespace InventoryDashboard.Domain;

/// <summary>One purchase-order line as the browser sent it, reduced to what cost validation needs.</summary>
public readonly record struct PricedLine(int ProductCode, string ProductName, decimal UnitCost);

/// <summary>
/// Purchase-order lines arrive from the page, so their unit costs are client-supplied. Before a
/// workpaper is saved the costs are re-read from the database and compared here, so an out-of-date
/// or tampered instruction can never become an approved purchase order.
/// </summary>
public static class PurchaseOrderCostValidator
{
    /// <summary>One cent, or a tenth of a percent on larger costs.</summary>
    private static decimal Tolerance(decimal unitCost) =>
        Math.Max(0.01m, Math.Abs(unitCost) * 0.001m);

    /// <summary>
    /// Returns null when every line still matches the database, otherwise a single operator-facing
    /// message naming the first problem.
    /// </summary>
    public static string? Validate(
        IReadOnlyList<PricedLine> lines,
        IReadOnlyDictionary<int, decimal> authoritativeUnitCosts)
    {
        foreach (var line in lines)
        {
            if (!authoritativeUnitCosts.TryGetValue(line.ProductCode, out var cost))
                return $"Product {line.ProductCode} ({line.ProductName}) is no longer present in the selected " +
                       "database. Refresh the dashboard and rebuild the order.";

            if (Math.Abs(line.UnitCost - cost) > Tolerance(cost))
                return $"Unit cost for {line.ProductName} changed from {line.UnitCost:0.0000} to {cost:0.0000}. " +
                       "Refresh the dashboard and rebuild the order so the saved purchase order matches current costs.";
        }

        return null;
    }
}
