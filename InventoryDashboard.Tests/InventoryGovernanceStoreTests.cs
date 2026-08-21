using InventoryDashboard;

namespace InventoryDashboard.Tests;

public sealed class InventoryGovernanceStoreTests
{
    [Fact]
    public async Task SaveAndLoad_PersistsAnnotationForTarget()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inventory-governance-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalInventoryGovernanceStore(path);
            await store.SaveAsync("SERVER", "DATABASE", new GovernanceAnnotationInput
            {
                ProductCode = 42,
                Classification = "do_not_reorder",
                Owner = "Purchasing",
                ReasonCode = "Supplier discontinued",
                DueDate = new DateTime(2026, 8, 20),
                Notes = "Confirm substitute product."
            });

            var annotations = await store.LoadAsync("SERVER", "DATABASE");
            var annotation = Assert.Single(annotations).Value;
            Assert.Equal("DO_NOT_REORDER", annotation.Classification);
            Assert.Equal("Purchasing", annotation.Owner);
            Assert.Equal(new DateTime(2026, 8, 20), annotation.DueDate);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task Load_IsolatesAnnotationsByTarget()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inventory-governance-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalInventoryGovernanceStore(path);
            await store.SaveAsync("SERVER-A", "DB-A", new GovernanceAnnotationInput { ProductCode = 42 });

            var otherTarget = await store.LoadAsync("SERVER-B", "DB-B");

            Assert.Empty(otherTarget);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
