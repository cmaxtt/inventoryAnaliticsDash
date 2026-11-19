namespace InventoryDashboard.Tests;

public sealed class ExpiryActionStoreTests
{
    [Fact]
    public async Task SaveAndLoad_IsScopedAndNormalizesStatus()
    {
        var path = Path.Combine(Path.GetTempPath(), $"expiry-actions-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalExpiryActionStore(path);
            await store.SaveAsync("SERVER", "DB", new ExpiryActionInput
            {
                RecordID = 42,
                Status = "in_progress",
                Owner = "Pharmacy",
                Notes = "Offer return"
            });

            var rows = await store.LoadAsync("SERVER", "DB");
            Assert.Equal("IN_PROGRESS", rows[42].Status);
            Assert.Equal("Pharmacy", rows[42].Owner);
            Assert.Empty(await store.LoadAsync("OTHER", "DB"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
