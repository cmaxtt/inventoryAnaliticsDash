using System.Text.Json;

namespace InventoryDashboard;

public interface IInventorySnapshotStore
{
    Task<InventoryTrendData> RecordAndLoadAsync(
        DashboardPayload payload,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Stores one aggregate per target and calendar day outside the POS database. The file contains
/// no credentials or product-level data and is safe to rebuild if deleted.
/// </summary>
public sealed class LocalInventorySnapshotStore : IInventorySnapshotStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalInventorySnapshotStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InventoryDashboard", "snapshots.json"))
    {
    }

    internal LocalInventorySnapshotStore(string path) => _path = path;

    public async Task<InventoryTrendData> RecordAndLoadAsync(
        DashboardPayload payload,
        CancellationToken cancellationToken = default)
    {
        if (!payload.Kpi.HasData || payload.Error is not null)
            return new InventoryTrendData();

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var all = await ReadAsync(cancellationToken);
            var snapshotDate = ParseSnapshotDate(payload.GeneratedAt);
            var targetRows = all.Where(x => SameTarget(x, payload)).ToList();
            var snapshot = new InventorySnapshot
            {
                SnapshotDate = snapshotDate,
                Server = payload.Server,
                Database = payload.Database,
                ProductCount = payload.Kpi.ProductCount,
                UnitsOnHand = payload.Kpi.UnitsOnHand,
                CostValue = payload.Kpi.CostValue,
                RetailValue = payload.Kpi.RetailValue,
                SalesRevenue30 = payload.Kpi.SalesRevenue30,
                StockoutItemCount = payload.Health.StockoutItemCount,
                DeadStockCostValue = payload.Health.DeadStockCostValue,
                ReorderInvestment = payload.Health.ReorderInvestment
            };

            var existing = all.FindIndex(x => SameTarget(x, payload) && x.SnapshotDate.Date == snapshotDate.Date);
            if (existing >= 0) all[existing] = snapshot;
            else all.Add(snapshot);

            var cutoff = snapshotDate.Date.AddDays(-365);
            all = all.Where(x => !SameTarget(x, payload) || x.SnapshotDate.Date >= cutoff).ToList();
            await WriteAsync(all, cancellationToken);

            return new InventoryTrendData
            {
                Daily = all.Where(x => SameTarget(x, payload))
                    .OrderBy(x => x.SnapshotDate)
                    .ToList()
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<InventorySnapshot>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return new List<InventorySnapshot>();

        try
        {
            var json = await File.ReadAllTextAsync(_path, cancellationToken);
            return JsonSerializer.Deserialize<List<InventorySnapshot>>(json) ?? new List<InventorySnapshot>();
        }
        catch (JsonException)
        {
            return new List<InventorySnapshot>();
        }
    }

    private async Task WriteAsync(List<InventorySnapshot> snapshots, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = _path + ".tmp";
        var json = JsonSerializer.Serialize(snapshots, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
        File.Move(temporaryPath, _path, true);
    }

    private static bool SameTarget(InventorySnapshot row, DashboardPayload payload)
        => string.Equals(row.Server, payload.Server, StringComparison.OrdinalIgnoreCase)
           && string.Equals(row.Database, payload.Database, StringComparison.OrdinalIgnoreCase);

    private static DateTime ParseSnapshotDate(string generatedAt)
        => DateTimeOffset.TryParse(generatedAt, out var parsed) ? parsed.LocalDateTime.Date : DateTime.Now.Date;
}
