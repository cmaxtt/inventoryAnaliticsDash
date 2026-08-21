using InventoryDashboard;

namespace InventoryDashboard.Tests;

public sealed class InventorySnapshotStoreTests
{
    [Fact]
    public async Task RecordAndLoad_ReplacesTheSameTargetAndDay()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inventory-snapshots-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalInventorySnapshotStore(path);
            var first = Payload("HPWIN11", "PVSQLDBN", new DateTime(2026, 8, 17), 100m);
            var second = Payload("HPWIN11", "PVSQLDBN", new DateTime(2026, 8, 17), 125m);

            await store.RecordAndLoadAsync(first);
            var trend = await store.RecordAndLoadAsync(second);

            var snapshot = Assert.Single(trend.Daily);
            Assert.Equal(125m, snapshot.CostValue);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task RecordAndLoad_IsolatesDatabaseTargets()
    {
        var path = Path.Combine(Path.GetTempPath(), $"inventory-snapshots-{Guid.NewGuid():N}.json");
        try
        {
            var store = new LocalInventorySnapshotStore(path);
            await store.RecordAndLoadAsync(Payload("SERVER-A", "DB-A", new DateTime(2026, 8, 17), 100m));
            await store.RecordAndLoadAsync(Payload("SERVER-B", "DB-B", new DateTime(2026, 8, 17), 200m));

            var trend = await store.RecordAndLoadAsync(Payload("SERVER-A", "DB-A", new DateTime(2026, 8, 18), 110m));

            Assert.Equal(2, trend.Daily.Count);
            Assert.All(trend.Daily, snapshot => Assert.Equal("SERVER-A", snapshot.Server));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static DashboardPayload Payload(string server, string database, DateTime date, decimal cost)
        => new()
        {
            Server = server,
            Database = database,
            GeneratedAt = date.ToString("O"),
            Kpi = new KpiData { CostValue = cost, ProductCount = 10 },
            Health = new InventoryHealth { StockoutItemCount = 2 }
        };
}
