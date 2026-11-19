using System;
using System.Collections.Generic;
using System.Linq;

namespace InventoryDashboard.Domain;

/// <summary>
/// Computes decision-ready inventory health, ABC Pareto classifications, and sales velocity measures
/// from a dashboard payload. Pure aggregation over the DTOs — no I/O, no database access.
/// </summary>
public static class InventoryHealthCalculator
{
    public static void ApplyAbcAndVelocity(List<ProductRow> products)
    {
        if (products == null || products.Count == 0) return;

        // 1. Calculate DailyVelocity and DaysOfCover
        foreach (var p in products)
        {
            p.DailyVelocity = p.UnitsSold30 > 0 ? Math.Round(p.UnitsSold30 / 30.0m, 2) : 0m;
            if (p.DailyVelocity > 0 && p.QOH >= 0)
            {
                p.DaysOfCover = (int)Math.Round(p.QOH / p.DailyVelocity);
            }
            else if (p.QOH < 0)
            {
                p.DaysOfCover = 0;
            }
            else
            {
                p.DaysOfCover = null;
            }

            // Demand-aware dynamic suggested order (ensures at least 30 days cover or POS min/reorder)
            var velocityCoverQty = p.DailyVelocity > 0 ? (int)Math.Ceiling(p.DailyVelocity * 30 - p.QOH) : 0;
            p.SuggestedDynamicOrderQty = Math.Max(p.SuggestedOrderQty, Math.Max(0, velocityCoverQty));

            // Classify velocity status
            var totalSales90 = Math.Max(p.UnitsSold90, p.UnitsSold30);
            if (p.QOH < 0)
            {
                p.VelocityStatus = "NEGATIVE";
            }
            else if (p.QOH == 0 && p.UnitsSold30 > 0)
            {
                p.VelocityStatus = "CRITICAL_OUT";
            }
            else if (p.QOH == 0)
            {
                p.VelocityStatus = "STOCKOUT";
            }
            else if (p.QOH > 0 && totalSales90 == 0)
            {
                p.VelocityStatus = "DEAD_STOCK";
            }
            else if (p.DaysOfCover.HasValue && p.DaysOfCover.Value <= 7 && p.DailyVelocity > 0)
            {
                p.VelocityStatus = "RUNOUT_RISK";
            }
            else if (p.DaysOfCover.HasValue && p.DaysOfCover.Value <= 14 && p.DailyVelocity > 0)
            {
                p.VelocityStatus = "LOW_COVER";
            }
            else if (p.DaysOfCover.HasValue && p.DaysOfCover.Value > 90 && p.DailyVelocity > 0)
            {
                p.VelocityStatus = "OVERSTOCKED";
            }
            else
            {
                p.VelocityStatus = "OPTIMAL";
            }
        }

        // 2. ABC Pareto Classification (combines sales revenue with stock value for comprehensive prioritization)
        var ranked = products
            .OrderByDescending(p => p.Revenue30 > 0 ? p.Revenue30 : p.CostValue)
            .ToList();

        var totalWeight = ranked.Sum(p => p.Revenue30 > 0 ? p.Revenue30 : (p.CostValue > 0 ? p.CostValue : 0));
        if (totalWeight > 0)
        {
            decimal cumulative = 0;
            foreach (var item in ranked)
            {
                var weight = item.Revenue30 > 0 ? item.Revenue30 : (item.CostValue > 0 ? item.CostValue : 0);
                cumulative += weight;
                var share = cumulative / totalWeight;
                if (share <= 0.80m || (share - (weight / totalWeight) < 0.80m))
                {
                    item.AbcClass = "A";
                }
                else if (share <= 0.95m || (share - (weight / totalWeight) < 0.95m))
                {
                    item.AbcClass = "B";
                }
                else
                {
                    item.AbcClass = "C";
                }
            }
        }
        else
        {
            foreach (var item in ranked) item.AbcClass = "C";
        }
    }

    public static void ApplyReplenishmentRisk(
        List<ProductRow> products,
        int leadTimeDays,
        int safetyStockDays,
        int targetCoverDays,
        DateTime asOfDate)
    {
        if (products == null || products.Count == 0) return;

        leadTimeDays = Math.Clamp(leadTimeDays, 0, 365);
        safetyStockDays = Math.Clamp(safetyStockDays, 0, 365);
        targetCoverDays = Math.Clamp(targetCoverDays, 1, 365);

        foreach (var p in products)
        {
            p.NetAvailableQty = p.QOH + Math.Max(0, p.QuantityOnPO);
            var hasDemand = p.DailyVelocity > 0;
            var days = hasDemand && p.NetAvailableQty >= 0
                ? (int)Math.Round(p.NetAvailableQty / p.DailyVelocity, MidpointRounding.AwayFromZero)
                : hasDemand ? 0 : (int?)null;

            p.DaysOfCoverIncludingOnOrder = days;
            p.ProjectedStockoutDate = hasDemand && days.HasValue
                ? asOfDate.Date.AddDays(days.Value)
                : null;
            var effectiveDays = days ?? int.MaxValue;

            var targetQty = hasDemand
                ? (int)Math.Ceiling(p.DailyVelocity * targetCoverDays)
                : Math.Max(0, p.MinStock);
            p.RecommendedOrderQty = Math.Max(0, targetQty - p.NetAvailableQty);
            p.RecommendedOrderQty = Math.Max(
                p.RecommendedOrderQty,
                Math.Max(0, p.SuggestedOrderQty - Math.Max(0, p.QuantityOnPO)));
            p.RecommendedOrderCost = p.RecommendedOrderQty * p.UnitCost;

            if (p.QOH < 0)
                p.ReplenishmentAction = "RECONCILE_NEGATIVE";
            else if (!hasDemand && p.QOH <= 0)
                p.ReplenishmentAction = "NO_DEMAND";
            else if (effectiveDays <= leadTimeDays + safetyStockDays)
                p.ReplenishmentAction = "ORDER_NOW";
            else if (effectiveDays <= leadTimeDays + safetyStockDays + 7)
                p.ReplenishmentAction = "ORDER_SOON";
            else if (p.MinStock > 0 && p.QOH <= p.MinStock)
                p.ReplenishmentAction = "BELOW_MINIMUM";
            else
                p.ReplenishmentAction = "COVERED";

            // Urgency rank, lowest first: a data error, an imminent stock-out, the upcoming
            // order window, the POS minimum breach, then everything that is simply short of the
            // target cover. Without a rank the queue is 11k+ rows sorted by money and cannot be
            // worked top-down.
            p.ReplenishmentPriority = p.ReplenishmentAction switch
            {
                "RECONCILE_NEGATIVE" => 1,
                "ORDER_NOW" => 2,
                "ORDER_SOON" => 3,
                "BELOW_MINIMUM" => 4,
                "COVERED" => 5,
                _ => 6
            };
        }
    }

    public static InventoryHealth Build(DashboardPayload payload)
    {
        var departments = payload.Departments ?? new List<DeptValue>();
        var negativeStock = payload.NegativeStock ?? new List<ProductRow>();
        var stockout = payload.Stockout ?? new List<ProductRow>();
        var reorder = payload.Reorder ?? new List<ProductRow>();
        var deadStock = payload.DeadStock ?? new List<ProductRow>();
        var products = payload.Products ?? new List<ProductRow>();

        var positiveDepartmentValue = departments.Where(d => d.CostValue > 0).Sum(d => d.CostValue);
        var topDepartment = departments.Where(d => d.CostValue > 0).MaxBy(d => d.CostValue);

        var classAItems = products.Where(p => p.AbcClass == "A").ToList();
        var totalCost = payload.Kpi.CostValue > 0 ? payload.Kpi.CostValue : 1;

        var deadCost = deadStock.Where(p => p.QOH > 0).Sum(p => p.CostValue);
        var runoutCount = products.Count(p => p.VelocityStatus == "RUNOUT_RISK");
        var criticalStockoutCount = products.Count(p => p.VelocityStatus == "CRITICAL_OUT");

        return new InventoryHealth
        {
            NegativeItemCount = negativeStock.Count,
            NegativeUnits = -negativeStock.Sum(row => (long)row.QOH),
            StockoutItemCount = stockout.Count,
            ReorderItemCount = reorder.Count,
            // Both totals must use the same quantities the replenishment plan displays
            // (RecommendedOrderQty/Cost). Summing the POS fallback (SuggestedOrderCost) here
            // understated the plan's own recommendation by about a third.
            ReorderInvestment = reorder.Sum(row => row.RecommendedOrderCost),
            SuggestedRetailValue = reorder.Sum(row => row.RecommendedOrderQty * row.UnitRetail),
            GrossMarginPct = payload.Kpi.CostValue == 0 ? 0 : payload.Kpi.GrossMargin / payload.Kpi.CostValue,
            MarginOnRetailPct = payload.Kpi.RetailValue == 0 ? 0 : payload.Kpi.GrossMargin / payload.Kpi.RetailValue,
            TopDepartment = topDepartment?.Department ?? "—",
            TopDepartmentSharePct = positiveDepartmentValue == 0 ? 0 : (topDepartment?.CostValue ?? 0) / positiveDepartmentValue,
            DeadStockItemCount = deadStock.Count,
            DeadStockCostValue = deadCost,
            RunoutRiskItemCount = runoutCount,
            CriticalStockoutCount = criticalStockoutCount,
            ClassAItemCount = classAItems.Count,
            ClassACostSharePct = classAItems.Sum(p => Math.Max(0, p.CostValue)) / totalCost,
            RealizedSalesMarginPct30 = payload.Kpi.SalesRevenue30 == 0 ? 0 : payload.Kpi.SalesGrossProfit30 / payload.Kpi.SalesRevenue30
        };
    }
}
