using System.Text.Json;

namespace InventoryDashboard;

public interface IExpiryActionStore
{
    Task<IReadOnlyDictionary<int, ExpiryActionAnnotation>> LoadAsync(string server, string database, CancellationToken cancellationToken = default);
    Task SaveAsync(string server, string database, ExpiryActionInput input, CancellationToken cancellationToken = default);
}

/// <summary>Stores expiry follow-up assignments locally; it never writes to the POS.</summary>
public sealed class LocalExpiryActionStore : IExpiryActionStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalExpiryActionStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InventoryDashboard", "expiry-actions.json")) { }

    internal LocalExpiryActionStore(string path) => _path = path;

    public async Task<IReadOnlyDictionary<int, ExpiryActionAnnotation>> LoadAsync(string server, string database, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return (await ReadAsync(cancellationToken)).Where(x => SameTarget(x, server, database)).ToDictionary(x => x.RecordID); }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(string server, string database, ExpiryActionInput input, CancellationToken cancellationToken = default)
    {
        if (input.RecordID <= 0) throw new ArgumentException("A valid expiry record is required.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rows = await ReadAsync(cancellationToken);
            var annotation = new ExpiryActionAnnotation
            {
                Server = server.Trim(),
                Database = database.Trim(),
                RecordID = input.RecordID,
                Status = NormalizeStatus(input.Status),
                Owner = input.Owner.Trim(),
                DueDate = input.DueDate?.Date,
                Notes = input.Notes.Trim(),
                UpdatedAt = DateTime.Now
            };
            var index = rows.FindIndex(x => SameTarget(x, server, database) && x.RecordID == input.RecordID);
            if (index >= 0) rows[index] = annotation; else rows.Add(annotation);
            await WriteAsync(rows, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    private async Task<List<ExpiryActionAnnotation>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return new();
        try { return JsonSerializer.Deserialize<List<ExpiryActionAnnotation>>(await File.ReadAllTextAsync(_path, cancellationToken)) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private async Task WriteAsync(List<ExpiryActionAnnotation> rows, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = _path + ".tmp";
        await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        File.Move(temporaryPath, _path, true);
    }

    private static bool SameTarget(ExpiryActionAnnotation row, string server, string database) =>
        string.Equals(row.Server, server, StringComparison.OrdinalIgnoreCase) && string.Equals(row.Database, database, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeStatus(string value) => value.Trim().ToUpperInvariant() switch
    {
        "IN_PROGRESS" => "IN_PROGRESS",
        "RESOLVED" => "RESOLVED",
        "DEFERRED" => "DEFERRED",
        _ => "OPEN"
    };
}
