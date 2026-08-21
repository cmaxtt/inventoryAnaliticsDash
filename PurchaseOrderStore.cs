using System.Text.Json;

namespace InventoryDashboard;

public interface IPurchaseOrderStore
{
    Task<IReadOnlyList<PurchaseOrderDraft>> LoadAsync(
        string server, string database, CancellationToken cancellationToken = default);

    Task<PurchaseOrderDraft> SaveAsync(
        string server, string database, PurchaseOrderDraftInput input, string status,
        CancellationToken cancellationToken = default);

    Task<PurchaseOrderDraft> UpdateStatusAsync(
        string server, string database, string reference, string status,
        CancellationToken cancellationToken = default);
}

/// <summary>Local PO lifecycle store. It never writes to the POS database.</summary>
public sealed class LocalPurchaseOrderStore : IPurchaseOrderStore
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LocalPurchaseOrderStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InventoryDashboard", "purchase-orders.json"))
    {
    }

    internal LocalPurchaseOrderStore(string path) => _path = path;

    public async Task<IReadOnlyList<PurchaseOrderDraft>> LoadAsync(
        string server, string database, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return (await ReadAsync(cancellationToken))
                .Where(x => SameTarget(x, server, database))
                .OrderByDescending(x => x.UpdatedAt)
                .ToList();
        }
        finally { _gate.Release(); }
    }

    public async Task<PurchaseOrderDraft> SaveAsync(
        string server, string database, PurchaseOrderDraftInput input, string status,
        CancellationToken cancellationToken = default)
    {
        if (input.VendorID <= 0 || string.IsNullOrWhiteSpace(input.VendorName))
            throw new ArgumentException("Select one configured supplier before saving a purchase order.");
        if (input.Lines.Count == 0 || input.Lines.Any(x => x.ProductCode <= 0 || x.OrderQty <= 0))
            throw new ArgumentException("A purchase order must contain at least one positive quantity line.");
        if (status is not ("DRAFT" or "APPROVED"))
            throw new ArgumentException("Unsupported purchase order status.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rows = await ReadAsync(cancellationToken);
            var now = DateTime.Now;
            var reference = string.IsNullOrWhiteSpace(input.Reference)
                ? $"PO-{now:yyyyMMdd-HHmmss}-V{input.VendorID}"
                : input.Reference.Trim();
            var existing = rows.FirstOrDefault(x => SameTarget(x, server, database) && x.Reference == reference);
            var draft = new PurchaseOrderDraft
            {
                Reference = reference,
                Server = server.Trim(),
                Database = database.Trim(),
                VendorID = input.VendorID,
                VendorName = input.VendorName.Trim(),
                VendorContact = input.VendorContact.Trim(),
                VendorPhone = input.VendorPhone.Trim(),
                VendorEmail = input.VendorEmail.Trim(),
                CurrencyCode = input.CurrencyCode.Trim().ToUpperInvariant(),
                Status = status,
                CreatedAt = existing?.CreatedAt ?? now,
                UpdatedAt = now,
                Lines = input.Lines.Select(line => new PurchaseOrderLine
                {
                    ProductCode = line.ProductCode,
                    ProductName = line.ProductName.Trim(),
                    Barcode = line.Barcode.Trim(),
                    Department = line.Department.Trim(),
                    PackSize = Math.Max(1, line.PackSize),
                    QuantityOnHand = line.QuantityOnHand,
                    OrderQty = line.OrderQty,
                    UnitCost = line.UnitCost,
                    LineCost = line.OrderQty * line.UnitCost
                }).ToList()
            };
            draft.TotalUnits = draft.Lines.Sum(x => x.OrderQty);
            draft.TotalCost = draft.Lines.Sum(x => x.LineCost);
            if (existing is null) rows.Add(draft);
            else rows[rows.IndexOf(existing)] = draft;
            await WriteAsync(rows, cancellationToken);
            return draft;
        }
        finally { _gate.Release(); }
    }

    public async Task<PurchaseOrderDraft> UpdateStatusAsync(
        string server, string database, string reference, string status,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reference)) throw new ArgumentException("PO reference is required.");
        if (status is not ("DRAFT" or "APPROVED" or "SUBMITTED" or "PARTIALLY_RECEIVED" or "RECEIVED" or "CANCELLED"))
            throw new ArgumentException("Unsupported purchase order status.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rows = await ReadAsync(cancellationToken);
            var draft = rows.FirstOrDefault(x => SameTarget(x, server, database) && x.Reference == reference)
                ?? throw new InvalidOperationException($"Purchase order {reference} was not found.");
            if (!CanTransition(draft.Status, status))
                throw new InvalidOperationException($"Cannot change a {draft.Status} PO to {status}.");

            draft.Status = status;
            draft.UpdatedAt = DateTime.Now;
            await WriteAsync(rows, cancellationToken);
            return draft;
        }
        finally { _gate.Release(); }
    }

    private async Task<List<PurchaseOrderDraft>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return new();
        try
        {
            var json = await File.ReadAllTextAsync(_path, cancellationToken);
            return JsonSerializer.Deserialize<List<PurchaseOrderDraft>>(json) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    private async Task WriteAsync(List<PurchaseOrderDraft> rows, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = _path + ".tmp";
        await File.WriteAllTextAsync(temporaryPath,
            JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        File.Move(temporaryPath, _path, true);
    }

    private static bool SameTarget(PurchaseOrderDraft row, string server, string database)
        => string.Equals(row.Server, server, StringComparison.OrdinalIgnoreCase)
           && string.Equals(row.Database, database, StringComparison.OrdinalIgnoreCase);

    private static bool CanTransition(string current, string next)
        => current switch
        {
            "DRAFT" => next is "DRAFT" or "APPROVED" or "CANCELLED",
            "APPROVED" => next is "APPROVED" or "SUBMITTED" or "CANCELLED",
            "SUBMITTED" => next is "SUBMITTED" or "PARTIALLY_RECEIVED" or "RECEIVED" or "CANCELLED",
            "PARTIALLY_RECEIVED" => next is "PARTIALLY_RECEIVED" or "RECEIVED",
            "RECEIVED" or "CANCELLED" => next == current,
            _ => false
        };
}
