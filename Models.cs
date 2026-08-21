using System.Collections.Generic;

namespace InventoryDashboard;

/// <summary>Top-line KPI cards for the dashboard.</summary>
public sealed class KpiData
{
    public int ProductCount { get; set; }
    public int ProductsWithStock { get; set; }
    public long UnitsOnHand { get; set; }
    public decimal CostValue { get; set; }
    public decimal RetailValue { get; set; }
    public decimal GrossMargin { get; set; }
    public bool HasData { get; set; } = true;

    // Sales Performance (30 Days)
    public decimal SalesRevenue30 { get; set; }
    public decimal SalesGrossProfit30 { get; set; }
    public long SalesUnits30 { get; set; }
    public decimal SalesMarginPct30 { get; set; }
}

/// <summary>One department row in the valuation/margin view.</summary>
public sealed class DeptValue
{
    public string Department { get; set; } = "";
    public int Products { get; set; }
    public long UnitsOnHand { get; set; }
    public decimal CostValue { get; set; }
    public decimal RetailValue { get; set; }
    public decimal GrossMargin { get; set; }
    public decimal MarginPct { get; set; }
    public int NegativeItems { get; set; }
    public int StockoutItems { get; set; }
    public int ReorderItems { get; set; }

    // Department Sales (30 Days)
    public decimal SalesRevenue30 { get; set; }
    public decimal SalesProfit30 { get; set; }
    public long SalesUnits30 { get; set; }
}

/// <summary>Summary of replenishment needs grouped by supplier/vendor.</summary>
public sealed class VendorSummary
{
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public int ReorderItemCount { get; set; }
    public int TotalOrderUnits { get; set; }
    public decimal TotalOrderCost { get; set; }
    public decimal TotalRetailValue { get; set; }
}

/// <summary>Read-only supplier purchasing and receipt coverage from the POS database.</summary>
public sealed class SupplierPerformanceRow
{
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public int PurchaseOrderCount { get; set; }
    public int ReceiptCount { get; set; }
    public int OrdersWithReceipts { get; set; }
    public decimal OrderedValue { get; set; }
    public decimal ReceivedValue { get; set; }
    public DateTime? LastReceiptDate { get; set; }
}

/// <summary>Coverage quality for receipt headers matched to legacy purchase orders.</summary>
public sealed class ReceiptLinkageSummary
{
    public int TotalReceiptCount { get; set; }
    public int LinkedReceiptCount { get; set; }
    public int UnlinkedReceiptCount { get; set; }
    public decimal UnlinkedReceiptValue { get; set; }
    public DateTime? LastUnlinkedReceiptDate { get; set; }
}

/// <summary>One receipt header that cannot currently be matched to a POS purchase order.</summary>
public sealed class ReceiptExceptionRow
{
    public int ReceiptID { get; set; }
    public DateTime ReceiptDate { get; set; }
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public decimal InvoiceNumber { get; set; }
    public int ItemCount { get; set; }
    public decimal PurchaseValue { get; set; }
    public int LegacyPoNumber { get; set; }
}

/// <summary>One read-only purchase order record from the POS database.</summary>
public sealed class PosPurchaseOrderRow
{
    public int PorderID { get; set; }
    public int LegacyPoNumber { get; set; }
    public string Reference { get; set; } = "";
    public string VendorName { get; set; } = "";
    public DateTime? OrderDate { get; set; }
    public DateTime? RequiredByDate { get; set; }
    public decimal OrderedValue { get; set; }
    public int ReceiptCount { get; set; }
    public DateTime? LastReceiptDate { get; set; }
}

/// <summary>Quality summary for the POS expiry-date feed.</summary>
public sealed class ExpiryDataQuality
{
    public int ActiveExpiryRows { get; set; }
    public int ValidFutureRows { get; set; }
    public int HistoricalRows { get; set; }
    public int MissingDateRows { get; set; }
    public int FlaggedExpiredRows { get; set; }
}

/// <summary>One valid future expiry batch with current inventory exposure.</summary>
public sealed class ExpiryRiskRow
{
    public int RecordID { get; set; }
    public int ProductCode { get; set; }
    public string ProductName { get; set; } = "";
    public string Department { get; set; } = "";
    public string VendorName { get; set; } = "";
    public DateTime ExpiryDate { get; set; }
    public int DaysToExpiry { get; set; }
    public int QuantityOnHand { get; set; }
    public int UnitsSold30 { get; set; }
    public int? EstimatedSellThroughDays { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostValue { get; set; }
    public string RiskBand { get; set; } = "PLAN";
    public string SellThroughStatus { get; set; } = "NO_RECENT_DEMAND";
    public string ActionStatus { get; set; } = "OPEN";
    public string ActionOwner { get; set; } = "";
    public DateTime? ActionDueDate { get; set; }
    public string ActionNotes { get; set; } = "";
}

public sealed class ExpiryActionAnnotation
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public int RecordID { get; set; }
    public string Status { get; set; } = "OPEN";
    public string Owner { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public string Notes { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

public sealed class ExpiryActionInput
{
    public int RecordID { get; set; }
    public string Status { get; set; } = "OPEN";
    public string Owner { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public string Notes { get; set; } = "";
}

/// <summary>One product-level stock/reorder/negative/sales/supplier row.</summary>
public sealed class ProductRow
{
    public int ProductCode { get; set; }
    public string ProductName { get; set; } = "";
    public string Department { get; set; } = "";
    public string Barcode { get; set; } = "";
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public string VendorContact { get; set; } = "";
    public string VendorPhone { get; set; } = "";
    public string VendorEmail { get; set; } = "";
    public int PurchaseByQty { get; set; }
    public int QuantityOnPO { get; set; }
    public int StockingUM { get; set; }
    public int QOH { get; set; }
    public int MinStock { get; set; }
    public int ReorderQty { get; set; }
    public string Status { get; set; } = "";
    public decimal CostValue { get; set; }
    public decimal RetailValue { get; set; }
    public decimal UnitCost { get; set; }      // VAT-exclusive cost per smallest sellable unit
    public decimal UnitRetail { get; set; }    // retail price per smallest sellable unit
    public int SuggestedOrderQty { get; set; }
    public decimal SuggestedOrderCost { get; set; }
    public decimal SuggestedRetailValue { get; set; }

    // Sales Velocity & Stock Cover Metrics
    public int UnitsSold30 { get; set; }
    public decimal Revenue30 { get; set; }
    public decimal GrossProfit30 { get; set; }
    public int UnitsSold90 { get; set; }
    public decimal Revenue90 { get; set; }
    public decimal DailyVelocity { get; set; }
    public int? DaysOfCover { get; set; }
    public string AbcClass { get; set; } = "C";
    public string VelocityStatus { get; set; } = "NORMAL";
    public int SuggestedDynamicOrderQty { get; set; }
    public int NetAvailableQty { get; set; }
    public int? DaysOfCoverIncludingOnOrder { get; set; }
    public DateTime? ProjectedStockoutDate { get; set; }
    public int RecommendedOrderQty { get; set; }
    public decimal RecommendedOrderCost { get; set; }
    public string ReplenishmentAction { get; set; } = "COVERED";
    public string OperationalClassification { get; set; } = "ACTIVE";
    public string ExceptionOwner { get; set; } = "";
    public string ExceptionReason { get; set; } = "";
    public DateTime? ExceptionDueDate { get; set; }
    public string ExceptionNotes { get; set; } = "";
}

public sealed class GovernanceAnnotation
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public int ProductCode { get; set; }
    public string Classification { get; set; } = "ACTIVE";
    public string Owner { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public string Notes { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

public sealed class GovernanceAnnotationInput
{
    public int ProductCode { get; set; }
    public string Classification { get; set; } = "ACTIVE";
    public string Owner { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public DateTime? DueDate { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class PurchaseOrderLine
{
    public int ProductCode { get; set; }
    public string ProductName { get; set; } = "";
    public string Barcode { get; set; } = "";
    public string Department { get; set; } = "";
    public int PackSize { get; set; }
    public int QuantityOnHand { get; set; }
    public int OrderQty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineCost { get; set; }
}

public sealed class PurchaseOrderDraftInput
{
    public string Reference { get; set; } = "";
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public string VendorContact { get; set; } = "";
    public string VendorPhone { get; set; } = "";
    public string VendorEmail { get; set; } = "";
    public string CurrencyCode { get; set; } = "TTD";
    public List<PurchaseOrderLine> Lines { get; set; } = new();
}

public sealed class PurchaseOrderDraft
{
    public string Reference { get; set; } = "";
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public int VendorID { get; set; }
    public string VendorName { get; set; } = "";
    public string VendorContact { get; set; } = "";
    public string VendorPhone { get; set; } = "";
    public string VendorEmail { get; set; } = "";
    public string CurrencyCode { get; set; } = "TTD";
    public string Status { get; set; } = "DRAFT";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int TotalUnits { get; set; }
    public decimal TotalCost { get; set; }
    public List<PurchaseOrderLine> Lines { get; set; } = new();
}

public sealed class PurchaseOrderStatusInput
{
    public string Reference { get; set; } = "";
    public string Status { get; set; } = "";
}

/// <summary>Decision-ready inventory health, sales velocity, and replenishment measures.</summary>
public sealed class InventoryHealth
{
    public int NegativeItemCount { get; set; }
    public long NegativeUnits { get; set; }
    public int StockoutItemCount { get; set; }
    public int ReorderItemCount { get; set; }
    public decimal ReorderInvestment { get; set; }
    public decimal SuggestedRetailValue { get; set; }
    public decimal GrossMarginPct { get; set; }
    public decimal TopDepartmentSharePct { get; set; }
    public string TopDepartment { get; set; } = "";

    // Advanced Health & Intelligence
    public int DeadStockItemCount { get; set; }
    public decimal DeadStockCostValue { get; set; }
    public int RunoutRiskItemCount { get; set; }
    public int CriticalStockoutCount { get; set; }
    public int ClassAItemCount { get; set; }
    public decimal ClassACostSharePct { get; set; }
    public decimal RealizedSalesMarginPct30 { get; set; }
}

/// <summary>One daily aggregate used for local trend reporting.</summary>
public sealed class InventorySnapshot
{
    public DateTime SnapshotDate { get; set; }
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public int ProductCount { get; set; }
    public long UnitsOnHand { get; set; }
    public decimal CostValue { get; set; }
    public decimal RetailValue { get; set; }
    public decimal SalesRevenue30 { get; set; }
    public int StockoutItemCount { get; set; }
    public decimal DeadStockCostValue { get; set; }
    public decimal ReorderInvestment { get; set; }
}

/// <summary>Historical daily aggregates available to the dashboard.</summary>
public sealed class InventoryTrendData
{
    public List<InventorySnapshot> Daily { get; set; } = new();
}

/// <summary>Connection settings exposed to the dashboard UI. The stored password is included
/// so the settings form can persist it across opens; it renders in a masked password field.</summary>
public sealed class ConnectionSettingsData
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public bool IntegratedSecurity { get; set; }
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Authentication { get; set; } = "";
}

/// <summary>Credentials and target sent from the dashboard UI for a connection test or save.</summary>
public sealed class ConnectionSettingsInput
{
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public bool IntegratedSecurity { get; set; }
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
}

/// <summary>Result of a read-only database connection test.</summary>
public sealed class ConnectionTestResult
{
    public bool Success { get; set; }
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public long ElapsedMilliseconds { get; set; }
    public string? Error { get; set; }
}

/// <summary>Complete payload pushed to the frontend dashboard.</summary>
public sealed class DashboardPayload
{
    public string GeneratedAt { get; set; } = "";
    public string Server { get; set; } = "";
    public string Database { get; set; } = "";
    public string CurrencyCode { get; set; } = "USD";
    public KpiData Kpi { get; set; } = new();
    public List<DeptValue> Departments { get; set; } = new();
    public List<VendorSummary> Vendors { get; set; } = new();
    public List<SupplierPerformanceRow> SupplierPerformance { get; set; } = new();
    public ReceiptLinkageSummary ReceiptLinkage { get; set; } = new();
    public List<ReceiptExceptionRow> ReceiptExceptions { get; set; } = new();
    public List<PosPurchaseOrderRow> PosPurchaseOrders { get; set; } = new();
    public ExpiryDataQuality ExpiryQuality { get; set; } = new();
    public List<ExpiryRiskRow> ExpiryRisks { get; set; } = new();
    public List<ProductRow> Products { get; set; } = new();
    public List<ProductRow> NegativeStock { get; set; } = new();
    public List<ProductRow> Reorder { get; set; } = new();
    public List<ProductRow> Stockout { get; set; } = new();
    public List<ProductRow> DeadStock { get; set; } = new();
    public List<ProductRow> FastMovers { get; set; } = new();
    public InventoryHealth Health { get; set; } = new();
    public InventoryTrendData Trends { get; set; } = new();
    public List<PurchaseOrderDraft> PurchaseOrders { get; set; } = new();
    public string? Warning { get; set; }
    public string? Error { get; set; }
}
