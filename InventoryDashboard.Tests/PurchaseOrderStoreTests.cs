using InventoryDashboard;

namespace InventoryDashboard.Tests;

public sealed class PurchaseOrderStoreTests
{
    [Fact]
    public async Task SaveAsync_CreatesDraftWithStableTotalsAndReference()
    {
        var path = Path.Combine(Path.GetTempPath(), $"purchase-orders-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalPurchaseOrderStore(path);
            var draft = await store.SaveAsync("SERVER", "DATABASE", Input(), "DRAFT");

            Assert.StartsWith("PO-", draft.Reference);
            Assert.Equal("DRAFT", draft.Status);
            Assert.Equal(12, draft.TotalUnits);
            Assert.Equal(30m, draft.TotalCost);
            Assert.Equal(30m, draft.Lines[0].LineCost);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveAsync_WithReferenceUpdatesDraftToApproved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"purchase-orders-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalPurchaseOrderStore(path);
            var first = await store.SaveAsync("SERVER", "DATABASE", Input(), "DRAFT");
            var input = Input();
            input.Reference = first.Reference;

            var approved = await store.SaveAsync("SERVER", "DATABASE", input, "APPROVED");

            Assert.Equal(first.Reference, approved.Reference);
            Assert.Equal("APPROVED", approved.Status);
            Assert.Equal(first.CreatedAt, approved.CreatedAt);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task UpdateStatusAsync_EnforcesLifecycleOrder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"purchase-orders-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalPurchaseOrderStore(path);
            var draft = await store.SaveAsync("SERVER", "DATABASE", Input(), "DRAFT");
            var approved = await store.UpdateStatusAsync("SERVER", "DATABASE", draft.Reference, "APPROVED");
            var submitted = await store.UpdateStatusAsync("SERVER", "DATABASE", draft.Reference, "SUBMITTED");
            var received = await store.UpdateStatusAsync("SERVER", "DATABASE", draft.Reference, "RECEIVED");

            Assert.Equal("APPROVED", approved.Status);
            Assert.Equal("SUBMITTED", submitted.Status);
            Assert.Equal("RECEIVED", received.Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.UpdateStatusAsync("SERVER", "DATABASE", draft.Reference, "CANCELLED"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task SaveAsync_RejectsAllSupplierOrEmptyOrders()
    {
        var path = Path.Combine(Path.GetTempPath(), $"purchase-orders-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalPurchaseOrderStore(path);
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.SaveAsync("SERVER", "DATABASE", new PurchaseOrderDraftInput { VendorName = "All suppliers" }, "DRAFT"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static PurchaseOrderDraftInput Input() => new()
    {
        VendorID = 7,
        VendorName = "Test Supplier",
        CurrencyCode = "TTD",
        Lines = new List<PurchaseOrderLine>
        {
            new() { ProductCode = 1001, ProductName = "Test item", OrderQty = 12, UnitCost = 2.5m }
        }
    };
}
