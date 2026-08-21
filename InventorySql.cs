namespace InventoryDashboard;

/// <summary>
/// Single source of truth for the inventory valuation expressions shared across every
/// report query. Business-rule definitions (VAT-exclusive cost, per-smallest-sellable-unit
/// retail, and the suggested-order fallback) live in exactly one place so a rule change
/// cannot drift between reports.
///
/// All fragments reference the <c>tblproducts</c> alias <c>p</c> and are embedded verbatim
/// into the read-only SELECT statements in <see cref="InventoryService"/>.
/// </summary>
internal static class InventorySql
{
    /// <summary>VAT-exclusive stock cost of the on-hand quantity, normalized to the smallest sellable unit.</summary>
    public const string CostValue =
        "CASE WHEN p.StockingUM > 1 THEN (p.LastUnitCost / p.StockingUM) * p.QuantityOnHand " +
        "ELSE p.LastUnitCost * p.QuantityOnHand END";

    /// <summary>Retail value of the on-hand quantity at the current selling price.</summary>
    public const string RetailValue =
        "CASE WHEN p.StockingUM > 1 THEN p.UnitRetSP * p.QuantityOnHand " +
        "ELSE p.SalesPrice1 * p.QuantityOnHand END";

    /// <summary>VAT-exclusive cost per smallest sellable unit (not scaled by quantity).</summary>
    public const string UnitCost =
        "CASE WHEN p.StockingUM > 1 THEN p.LastUnitCost / p.StockingUM ELSE p.LastUnitCost END";

    /// <summary>Retail price per smallest sellable unit (not scaled by quantity).</summary>
    public const string UnitRetail =
        "CASE WHEN p.StockingUM > 1 THEN p.UnitRetSP ELSE p.SalesPrice1 END";

    /// <summary>
    /// Suggested order quantity: the configured reorder quantity when set, otherwise the
    /// gap back up to minimum stock. Zero when neither is meaningful.
    /// </summary>
    public const string SuggestedOrderQty =
        "CASE WHEN ISNULL(p.ReorderQuantity, 0) > 0 THEN p.ReorderQuantity " +
        "WHEN ISNULL(p.MinimumStock, 0) > p.QuantityOnHand THEN p.MinimumStock - p.QuantityOnHand " +
        "ELSE 0 END";
}
