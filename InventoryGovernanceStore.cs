using System.Text.Json;

namespace InventoryDashboard;

public interface IInventoryGovernanceStore
{
    Task<IReadOnlyDictionary<int, GovernanceAnnotation>> LoadAsync(
        string server, string database, CancellationToken cancellationToken = default);

    Task SaveAsync(
        string server, string database, GovernanceAnnotationInput input,
        CancellationToken cancellationToken = default);
}

/// <summary>Stores operational labels and exception follow-up notes locally, never in the POS.</summary>
public sealed class LocalInventoryGovernanceStore : IInventoryGovernanceStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalInventoryGovernanceStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InventoryDashboard", "governance.json"))
    {
    }

    internal LocalInventoryGovernanceStore(string path) => _path = path;

    public async Task<IReadOnlyDictionary<int, GovernanceAnnotation>> LoadAsync(
        string server, string database, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rows = await ReadAsync(cancellationToken);
            return rows.Where(x => SameTarget(x, server, database))
                .ToDictionary(x => x.ProductCode);
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(
        string server, string database, GovernanceAnnotationInput input,
        CancellationToken cancellationToken = default)
    {
        if (input.ProductCode <= 0) throw new ArgumentException("A valid product code is required.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rows = await ReadAsync(cancellationToken);
            var annotation = new GovernanceAnnotation
            {
                Server = server.Trim(),
                Database = database.Trim(),
                ProductCode = input.ProductCode,
                Classification = NormalizeClassification(input.Classification),
                Owner = input.Owner.Trim(),
                ReasonCode = input.ReasonCode.Trim(),
                DueDate = input.DueDate?.Date,
                Notes = input.Notes.Trim(),
                UpdatedAt = DateTime.Now
            };
            var index = rows.FindIndex(x => SameTarget(x, server, database) && x.ProductCode == input.ProductCode);
            if (index >= 0) rows[index] = annotation;
            else rows.Add(annotation);
            await WriteAsync(rows, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    private async Task<List<GovernanceAnnotation>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return new List<GovernanceAnnotation>();
        try
        {
            var json = await File.ReadAllTextAsync(_path, cancellationToken);
            return JsonSerializer.Deserialize<List<GovernanceAnnotation>>(json) ?? new();
        }
        catch (JsonException) { return new List<GovernanceAnnotation>(); }
    }

    private async Task WriteAsync(List<GovernanceAnnotation> rows, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = _path + ".tmp";
        await File.WriteAllTextAsync(temporaryPath,
            JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        File.Move(temporaryPath, _path, true);
    }

    private static bool SameTarget(GovernanceAnnotation row, string server, string database)
        => string.Equals(row.Server, server, StringComparison.OrdinalIgnoreCase)
           && string.Equals(row.Database, database, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeClassification(string value)
        => value.Trim().ToUpperInvariant() switch
        {
            "SEASONAL" => "SEASONAL",
            "DISCONTINUED" => "DISCONTINUED",
            "SPECIAL_ORDER" => "SPECIAL_ORDER",
            "DO_NOT_REORDER" => "DO_NOT_REORDER",
            "SUPPLIER_UNAVAILABLE" => "SUPPLIER_UNAVAILABLE",
            _ => "ACTIVE"
        };
}
