using System.Collections.Generic;
using InventoryDashboard;
using InventoryDashboard.Domain;
using Xunit;

namespace InventoryDashboard.Tests;

public class InventoryHealthCalculatorTests
{
    private static DashboardPayload Payload(
        KpiData? kpi = null,
        List<DeptValue>? departments = null,
        List<ProductRow>? products = null,
        List<ProductRow>? negative = null,
        List<ProductRow>? stockout = null,
        List<ProductRow>? reorder = null,
        List<ProductRow>? deadStock = null) => new()
        {
            Kpi = kpi ?? new KpiData(),
            Departments = departments ?? new List<DeptValue>(),
            Products = products ?? new List<ProductRow>(),
            NegativeStock = negative ?? new List<ProductRow>(),
            Stockout = stockout ?? new List<ProductRow>(),
            Reorder = reorder ?? new List<ProductRow>(),
            DeadStock = deadStock ?? new List<ProductRow>()
        };

    [Fact]
    public void EmptyPayload_YieldsZeroesAndDash()
    {
        var h = InventoryHealthCalculator.Build(Payload());

        Assert.Equal(0, h.NegativeItemCount);
        Assert.Equal(0, h.NegativeUnits);
        Assert.Equal(0, h.StockoutItemCount);
        Assert.Equal(0, h.ReorderItemCount);
        Assert.Equal(0m, h.ReorderInvestment);
        Assert.Equal(0m, h.SuggestedRetailValue);
        Assert.Equal(0m, h.GrossMarginPct);
        Assert.Equal("—", h.TopDepartment);
        Assert.Equal(0m, h.TopDepartmentSharePct);
        Assert.Equal(0, h.DeadStockItemCount);
        Assert.Equal(0m, h.DeadStockCostValue);
    }

    [Fact]
    public void NegativeUnits_IsNegatedSumOfNegativeQoh()
    {
        var payload = Payload(negative: new List<ProductRow>
        {
            new() { QOH = -5 },
            new() { QOH = -3 }
        });

        var h = InventoryHealthCalculator.Build(payload);

        Assert.Equal(2, h.NegativeItemCount);
        Assert.Equal(8, h.NegativeUnits);
    }

    [Fact]
    public void ReorderTotals_UseTheRecommendedQuantitiesThePlanDisplays()
    {
        // The replenishment view totals RecommendedOrderQty/Cost. The summary tiles must use the
        // same basis or the "Replenishment capital" KPI contradicts the plan it summarises.
        var payload = Payload(reorder: new List<ProductRow>
        {
            new() { RecommendedOrderCost = 100m, RecommendedOrderQty = 2, UnitRetail = 80m, SuggestedOrderCost = 900m, SuggestedRetailValue = 900m },
            new() { RecommendedOrderCost = 50m, RecommendedOrderQty = 3, UnitRetail = 30m, SuggestedOrderCost = 1m, SuggestedRetailValue = 1m }
        });

        var h = InventoryHealthCalculator.Build(payload);

        Assert.Equal(2, h.ReorderItemCount);
        Assert.Equal(150m, h.ReorderInvestment);
        Assert.Equal(250m, h.SuggestedRetailValue);
    }

    [Fact]
    public void MarginOnRetailPct_IsComparableWithRealizedSalesMargin()
    {
        var payload = Payload(kpi: new KpiData { CostValue = 100m, RetailValue = 200m, GrossMargin = 100m });

        var h = InventoryHealthCalculator.Build(payload);

        Assert.Equal(0.5m, h.MarginOnRetailPct);
        Assert.Equal(1m, h.GrossMarginPct); // markup on cost stays available
    }

    [Fact]
    public void MarginOnRetailPct_ZeroRetail_IsZero()
    {
        var payload = Payload(kpi: new KpiData { RetailValue = 0m, GrossMargin = 50m });

        Assert.Equal(0m, InventoryHealthCalculator.Build(payload).MarginOnRetailPct);
    }

    [Fact]
    public void GrossMarginPct_IsMarginOverCost()
    {
        var payload = Payload(kpi: new KpiData { CostValue = 100m, GrossMargin = 43.4m });

        Assert.Equal(0.434m, InventoryHealthCalculator.Build(payload).GrossMarginPct);
    }

    [Fact]
    public void GrossMarginPct_ZeroCost_IsZero()
    {
        var payload = Payload(kpi: new KpiData { CostValue = 0m, GrossMargin = 50m });

        Assert.Equal(0m, InventoryHealthCalculator.Build(payload).GrossMarginPct);
    }

    [Fact]
    public void TopDepartment_AndShare_UseLargestPositiveCost()
    {
        var payload = Payload(departments: new List<DeptValue>
        {
            new() { Department = "DISPENSARY", CostValue = 60m },
            new() { Department = "OTC", CostValue = 30m },
            new() { Department = "VITAMINS", CostValue = 10m },
            new() { Department = "LOSS", CostValue = -5m } // excluded from positive share
        });

        var h = InventoryHealthCalculator.Build(payload);

        Assert.Equal("DISPENSARY", h.TopDepartment);
        Assert.Equal(0.6m, h.TopDepartmentSharePct);
    }

    [Fact]
    public void TopDepartment_NoPositiveCost_YieldsDashAndZero()
    {
        var payload = Payload(departments: new List<DeptValue>
        {
            new() { Department = "LOSS", CostValue = -5m }
        });

        var h = InventoryHealthCalculator.Build(payload);

        Assert.Equal("—", h.TopDepartment);
        Assert.Equal(0m, h.TopDepartmentSharePct);
    }

    [Fact]
    public void ApplyAbcAndVelocity_CalculatesDailyVelocityAndDaysCover()
    {
        var products = new List<ProductRow>
        {
            new() { ProductCode = 1, QOH = 60, UnitsSold30 = 30, UnitsSold90 = 90 }, // 1.0 unit/day => 60 days cover (Optimal)
            new() { ProductCode = 2, QOH = 5, UnitsSold30 = 30, UnitsSold90 = 60 },  // 1.0 unit/day => 5 days cover (Runout Risk)
            new() { ProductCode = 3, QOH = 0, UnitsSold30 = 15, UnitsSold90 = 45 },  // 0.5 unit/day => 0 QOH (Critical Out)
            new() { ProductCode = 4, QOH = 100, UnitsSold30 = 0, UnitsSold90 = 0, CostValue = 500m } // Dead Stock
        };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);

        Assert.Equal(1.0m, products[0].DailyVelocity);
        Assert.Equal(60, products[0].DaysOfCover);
        Assert.Equal("OPTIMAL", products[0].VelocityStatus);

        Assert.Equal(1.0m, products[1].DailyVelocity);
        Assert.Equal(5, products[1].DaysOfCover);
        Assert.Equal("RUNOUT_RISK", products[1].VelocityStatus);

        Assert.Equal(0.5m, products[2].DailyVelocity);
        Assert.Equal("CRITICAL_OUT", products[2].VelocityStatus);

        Assert.Equal(0m, products[3].DailyVelocity);
        Assert.Null(products[3].DaysOfCover);
        Assert.Equal("DEAD_STOCK", products[3].VelocityStatus);
    }

    [Fact]
    public void ApplyAbcAndVelocity_AssignsAbcClassesCorrectly()
    {
        var products = new List<ProductRow>
        {
            new() { ProductCode = 1, Revenue30 = 800m }, // 80% of 1000m => Class A
            new() { ProductCode = 2, Revenue30 = 150m }, // 15% of 1000m => Class B
            new() { ProductCode = 3, Revenue30 = 50m }   // 5% of 1000m => Class C
        };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);

        Assert.Equal("A", products[0].AbcClass);
        Assert.Equal("B", products[1].AbcClass);
        Assert.Equal("C", products[2].AbcClass);
    }

    [Fact]
    public void ApplyAbcAndVelocity_ComputesDynamicSuggestedOrderQty_BasedOnVelocity()
    {
        var products = new List<ProductRow>
        {
            // Daily velocity = 2.0/day. 30 days cover = 60 units. QOH = 10. Gap = 50 units.
            // SuggestedOrderQty from POS is 20. SuggestedDynamicOrderQty should be max(20, 50) = 50.
            new()
            {
                ProductCode = 1,
                QOH = 10,
                UnitsSold30 = 60,
                MinStock = 15,
                SuggestedOrderQty = 20
            },
            // Daily velocity = 0.5/day. 30 days cover = 15 units. QOH = 25 (overstocked relative to 30d).
            // POS SuggestedOrderQty is 0. SuggestedDynamicOrderQty should be 0.
            new()
            {
                ProductCode = 2,
                QOH = 25,
                UnitsSold30 = 15,
                MinStock = 10,
                SuggestedOrderQty = 0
            }
        };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);

        Assert.Equal(2.0m, products[0].DailyVelocity);
        Assert.Equal(50, products[0].SuggestedDynamicOrderQty);

        Assert.Equal(0.5m, products[1].DailyVelocity);
        Assert.Equal(0, products[1].SuggestedDynamicOrderQty);
    }

    [Fact]
    public void ApplyReplenishmentRisk_UsesOnOrderStockAndProjectsStockout()
    {
        var products = new List<ProductRow>
        {
            new()
            {
                QOH = 10,
                QuantityOnPO = 20,
                UnitsSold30 = 60,
                UnitCost = 4m,
                MinStock = 12
            }
        };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);
        InventoryHealthCalculator.ApplyReplenishmentRisk(products, 7, 7, 30, new DateTime(2026, 8, 17));

        var product = products[0];
        Assert.Equal(30, product.NetAvailableQty);
        Assert.Equal(15, product.DaysOfCoverIncludingOnOrder);
        Assert.Equal(new DateTime(2026, 9, 1), product.ProjectedStockoutDate);
        Assert.Equal(30, product.RecommendedOrderQty);
        Assert.Equal(120m, product.RecommendedOrderCost);
        Assert.Equal("ORDER_SOON", product.ReplenishmentAction);
    }

    [Fact]
    public void ApplyReplenishmentRisk_DoesNotRecommendNoDemandStockout()
    {
        var products = new List<ProductRow> { new() { QOH = 0, QuantityOnPO = 0 } };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);
        InventoryHealthCalculator.ApplyReplenishmentRisk(products, 7, 7, 30, new DateTime(2026, 8, 17));

        Assert.Equal(0, products[0].RecommendedOrderQty);
        Assert.Null(products[0].ProjectedStockoutDate);
        Assert.Equal("NO_DEMAND", products[0].ReplenishmentAction);
    }

    [Fact]
    public void ApplyReplenishmentRisk_RanksTheQueueByUrgency()
    {
        // The queue is thousands of rows; without a rank it can only be sorted by money.
        var products = new List<ProductRow>
        {
            new() { ProductCode = 1, QOH = -4, UnitsSold30 = 0 },          // data error
            new() { ProductCode = 2, QOH = 0, UnitsSold30 = 300 },          // out of stock, real demand
            new() { ProductCode = 3, QOH = 1000, UnitsSold30 = 30 }         // ~3 years of cover
        };

        InventoryHealthCalculator.ApplyAbcAndVelocity(products);
        InventoryHealthCalculator.ApplyReplenishmentRisk(products, 7, 7, 30, new DateTime(2026, 8, 17));

        Assert.Equal("RECONCILE_NEGATIVE", products[0].ReplenishmentAction);
        Assert.Equal("ORDER_NOW", products[1].ReplenishmentAction);
        Assert.True(products[0].ReplenishmentPriority < products[1].ReplenishmentPriority);
        Assert.True(products[1].ReplenishmentPriority < products[2].ReplenishmentPriority);
        Assert.Equal("COVERED", products[2].ReplenishmentAction);
    }

    [Fact]
    public void Build_CalculatesAdvancedHealthMetrics()
    {
        var products = new List<ProductRow>
        {
            new() { ProductCode = 1, VelocityStatus = "CRITICAL_OUT", AbcClass = "A", CostValue = 1000m },
            new() { ProductCode = 2, VelocityStatus = "RUNOUT_RISK", AbcClass = "A", CostValue = 500m },
            new() { ProductCode = 3, VelocityStatus = "OPTIMAL", AbcClass = "B", CostValue = 200m }
        };
        var deadStock = new List<ProductRow>
        {
            new() { ProductCode = 4, QOH = 10, CostValue = 350m }
        };
        var kpi = new KpiData
        {
            CostValue = 2000m,
            SalesRevenue30 = 10000m,
            SalesGrossProfit30 = 3500m
        };

        var payload = Payload(kpi: kpi, products: products, deadStock: deadStock);
        var health = InventoryHealthCalculator.Build(payload);

        Assert.Equal(1, health.CriticalStockoutCount);
        Assert.Equal(1, health.RunoutRiskItemCount);
        Assert.Equal(1, health.DeadStockItemCount);
        Assert.Equal(350m, health.DeadStockCostValue);
        Assert.Equal(2, health.ClassAItemCount);
        Assert.Equal(0.75m, health.ClassACostSharePct); // 1500 / 2000 = 0.75
        Assert.Equal(0.35m, health.RealizedSalesMarginPct30); // 3500 / 10000 = 0.35
    }
}
