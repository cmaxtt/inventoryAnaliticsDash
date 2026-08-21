using System.Text.Json;
using InventoryDashboard;

namespace InventoryDashboard.Tests;

/// <summary>
/// Pins the C# <-> JavaScript data contract: the frontend (wwwroot/app.js) reads these
/// exact property names. If a DTO rename silently breaks a field, these tests fail first.
/// </summary>
public class DashboardContractTests
{
    [Fact]
    public void Payload_SerializesWithFrontendPropertyNames()
    {
        var payload = new DashboardPayload();
        var json = JsonSerializer.Serialize(payload);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        foreach (var key in new[]
                 {
                     "GeneratedAt", "Server", "Database", "CurrencyCode", "Kpi",
                     "Departments", "Vendors", "SupplierPerformance", "ReceiptLinkage", "ReceiptExceptions", "PosPurchaseOrders", "ExpiryQuality", "ExpiryRisks", "Products", "NegativeStock", "Reorder", "Stockout",
                     "DeadStock", "FastMovers", "Health", "Trends", "PurchaseOrders", "Warning", "Error"
                 })
            Assert.True(root.TryGetProperty(key, out _), $"missing payload key {key}");

        foreach (var key in new[]
                 {
                     "ProductCount", "ProductsWithStock", "UnitsOnHand",
                     "CostValue", "RetailValue", "GrossMargin",
                     "SalesRevenue30", "SalesGrossProfit30", "SalesUnits30", "SalesMarginPct30"
                 })
            Assert.True(root.GetProperty("Kpi").TryGetProperty(key, out _), $"missing Kpi.{key}");

        foreach (var key in new[]
                 {
                     "NegativeItemCount", "NegativeUnits", "StockoutItemCount",
                     "ReorderItemCount", "ReorderInvestment", "SuggestedRetailValue",
                     "GrossMarginPct", "TopDepartment", "TopDepartmentSharePct",
                     "DeadStockItemCount", "DeadStockCostValue", "RunoutRiskItemCount",
                     "CriticalStockoutCount", "ClassAItemCount", "ClassACostSharePct",
                     "RealizedSalesMarginPct30"
                 })
            Assert.True(root.GetProperty("Health").TryGetProperty(key, out _), $"missing Health.{key}");

        Assert.True(root.GetProperty("Trends").TryGetProperty("Daily", out _), "missing Trends.Daily");
    }

    [Fact]
    public void DeptValue_SerializesWithFrontendPropertyNames()
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DeptValue()));
        foreach (var key in new[]
                 {
                     "Department", "Products", "UnitsOnHand", "CostValue", "RetailValue",
                     "GrossMargin", "MarginPct", "NegativeItems", "StockoutItems", "ReorderItems",
                     "SalesRevenue30", "SalesProfit30", "SalesUnits30"
                 })
            Assert.True(doc.RootElement.TryGetProperty(key, out _), $"missing DeptValue.{key}");
    }

    [Fact]
    public void VendorSummary_SerializesWithFrontendPropertyNames()
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new VendorSummary()));
        foreach (var key in new[]
                 {
                     "VendorID", "VendorName", "Contact", "Phone", "Email",
                     "ReorderItemCount", "TotalOrderUnits", "TotalOrderCost", "TotalRetailValue"
                 })
            Assert.True(doc.RootElement.TryGetProperty(key, out _), $"missing VendorSummary.{key}");
    }

    [Fact]
    public void ProductRow_SerializesWithFrontendPropertyNames()
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new ProductRow()));
        foreach (var key in new[]
                 {
                     "ProductCode", "ProductName", "Department", "Barcode", "VendorID", "VendorName",
                     "VendorContact", "VendorPhone", "VendorEmail", "PurchaseByQty", "QuantityOnPO",
                     "StockingUM", "QOH", "MinStock", "ReorderQty", "Status", "CostValue", "RetailValue",
                     "UnitCost", "UnitRetail", "SuggestedOrderQty", "SuggestedOrderCost",
                     "SuggestedRetailValue", "UnitsSold30", "Revenue30", "GrossProfit30",
                     "UnitsSold90", "Revenue90", "DailyVelocity", "DaysOfCover",
                     "AbcClass", "VelocityStatus", "SuggestedDynamicOrderQty", "NetAvailableQty",
                     "DaysOfCoverIncludingOnOrder", "ProjectedStockoutDate", "RecommendedOrderQty",
                     "RecommendedOrderCost", "ReplenishmentAction", "OperationalClassification",
                     "ExceptionOwner", "ExceptionReason", "ExceptionDueDate", "ExceptionNotes"
                 })
            Assert.True(doc.RootElement.TryGetProperty(key, out _), $"missing ProductRow.{key}");
    }
}
