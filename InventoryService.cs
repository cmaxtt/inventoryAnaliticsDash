using InventoryDashboard.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace InventoryDashboard;

/// <summary>
/// Read-only inventory, sales analytics, and supplier purchasing engine.
/// Computes inventory valuation, 30/90-day sales velocity, Days of Cover,
/// ABC Pareto classification, vendor purchase orders, and exception lists.
/// </summary>
public sealed class InventoryService
{
    private readonly AppConfig _config;
    private readonly IDatabaseConnectionTester _connectionTester;
    private readonly IInventorySnapshotStore _snapshotStore;
    private readonly IInventoryGovernanceStore _governanceStore;
    private readonly IPurchaseOrderStore _purchaseOrderStore;
    private readonly IExpiryActionStore _expiryActionStore;
    private readonly ILogger<InventoryService> _logger;

    public InventoryService(
        AppConfig config,
        IDatabaseConnectionTester connectionTester,
        IInventorySnapshotStore snapshotStore,
        IInventoryGovernanceStore governanceStore,
        IPurchaseOrderStore purchaseOrderStore,
        IExpiryActionStore expiryActionStore,
        ILogger<InventoryService> logger)
    {
        _config = config;
        _connectionTester = connectionTester;
        _snapshotStore = snapshotStore;
        _governanceStore = governanceStore;
        _purchaseOrderStore = purchaseOrderStore;
        _expiryActionStore = expiryActionStore;
        _logger = logger;
    }

    private string LiveFilter()
    {
        var predicates = new List<string>();
        if (_config.Filters.ExcludeInactive) predicates.Add("p.Inactive = 0");
        if (_config.Filters.ExcludeItemClass4) predicates.Add("p.ItemClass <> 4");
        return predicates.Count == 0 ? "1=1" : string.Join(" AND ", predicates);
    }

    public async Task<DashboardPayload> LoadDashboardAsync(CancellationToken cancellationToken = default)
    {
        var payload = new DashboardPayload
        {
            Server = _config.Connection.Server,
            Database = _config.Connection.Database,
            CurrencyCode = CurrencyRules.Normalize(_config.Reporting.CurrencyCode),
            Organization = new OrganizationInfo
            {
                Name = _config.Organization.Name?.Trim() ?? "",
                Address = _config.Organization.Address?.Trim() ?? "",
                Phone = _config.Organization.Phone?.Trim() ?? ""
            },
            StaleWarningDays = Math.Clamp(_config.Reporting.StaleDataWarningDays, 1, 365),
            GeneratedAt = DateTimeOffset.Now.ToString("O"),
            Warning = _config.ConfigurationWarning
        };

        var stopwatch = Stopwatch.StartNew();
        _logger.LogInformation(
            "Refresh started. Target={Server}/{Database} Isolation=ReadUncommitted (timeout {Timeout}s)",
            _config.Connection.Server, _config.Connection.Database,
            _config.Connection.CommandTimeoutSeconds);

        try
        {
            await using var connection = new SqlConnection(_config.Connection.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);

            // Reporting only: read uncommitted so the multi-table sales scans never take shared
            // locks that the POS needs for its own inserts. RCSI is off on the POS databases, so
            // the default READ COMMITTED would hold locks for the whole refresh.
            await using (var isolation = CreateCommand("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;", connection))
                await isolation.ExecuteNonQueryAsync(cancellationToken);

            payload.Kpi = await LoadKpiAsync(connection, cancellationToken);

            // Every sales window is anchored to MAX(InvoiceDate), so a target whose POS stopped
            // posting still looks current. Surface the anchor date and warn when it is stale.
            payload.DataAsOf = payload.Kpi.DataAsOf;
            var staleness = DataFreshness.Describe(payload.Kpi.DataAsOf, DateTime.Now, payload.StaleWarningDays);
            if (staleness is not null)
                payload.Warning = string.IsNullOrWhiteSpace(payload.Warning)
                    ? staleness
                    : payload.Warning + " " + staleness;
            payload.Departments = await LoadDepartmentsAsync(connection, cancellationToken);
            payload.SupplierPerformance = await LoadSupplierPerformanceAsync(connection, cancellationToken);
            payload.ReceiptLinkage = await LoadReceiptLinkageAsync(connection, cancellationToken);
            payload.ReceiptExceptions = await LoadReceiptExceptionsAsync(connection, cancellationToken);
            payload.PosPurchaseOrders = await LoadPosPurchaseOrdersAsync(connection, cancellationToken);
            payload.ExpiryQuality = await LoadExpiryQualityAsync(connection, cancellationToken);
            payload.ExpiryRisks = await LoadExpiryRisksAsync(connection, cancellationToken);
            try
            {
                var actions = await _expiryActionStore.LoadAsync(payload.Server, payload.Database, cancellationToken);
                foreach (var row in payload.ExpiryRisks)
                {
                    if (!actions.TryGetValue(row.RecordID, out var action)) continue;
                    row.ActionStatus = action.Status; row.ActionOwner = action.Owner; row.ActionDueDate = action.DueDate; row.ActionNotes = action.Notes;
                }
            }
            catch (Exception actionException) when (actionException is not OperationCanceledException)
            {
                _logger.LogWarning(actionException, "Local expiry action annotations could not be loaded.");
            }
            payload.Products = await LoadAllProductsWithVelocityAsync(connection, cancellationToken);
            try
            {
                var annotations = await _governanceStore.LoadAsync(
                    payload.Server, payload.Database, cancellationToken);
                foreach (var product in payload.Products)
                {
                    if (!annotations.TryGetValue(product.ProductCode, out var annotation)) continue;
                    product.OperationalClassification = annotation.Classification;
                    product.ExceptionOwner = annotation.Owner;
                    product.ExceptionReason = annotation.ReasonCode;
                    product.ExceptionDueDate = annotation.DueDate;
                    product.ExceptionNotes = annotation.Notes;
                }
            }
            catch (Exception governanceException) when (governanceException is not OperationCanceledException)
            {
                _logger.LogWarning(governanceException, "Local inventory governance annotations could not be loaded.");
                payload.Warning = string.IsNullOrWhiteSpace(payload.Warning)
                    ? "Current data loaded, but local exception annotations were unavailable."
                    : payload.Warning + " Local exception annotations were unavailable.";
            }

            // Compute ABC, Days of Cover, and Velocity Statuses
            InventoryHealthCalculator.ApplyAbcAndVelocity(payload.Products);
            InventoryHealthCalculator.ApplyReplenishmentRisk(
                payload.Products,
                _config.Replenishment.LeadTimeDays,
                _config.Replenishment.SafetyStockDays,
                _config.Replenishment.TargetCoverDays,
                DateTime.Now);

            // Populate derived filtered queues
            payload.NegativeStock = payload.Products
                .Where(p => p.QOH < 0)
                .OrderBy(p => p.QOH)
                .ToList();

            payload.Stockout = payload.Products
                .Where(p => p.QOH == 0)
                .OrderByDescending(p => p.SuggestedRetailValue > 0 ? p.SuggestedRetailValue : p.Revenue30)
                .ToList();

            payload.Reorder = payload.Products
                .Where(p => p.OperationalClassification is not "DISCONTINUED" and not "DO_NOT_REORDER"
                    && (p.RecommendedOrderQty > 0 || p.ReplenishmentAction is "ORDER_NOW" or "ORDER_SOON" or "BELOW_MINIMUM"))
                .OrderBy(p => p.ReplenishmentPriority)
                .ThenByDescending(p => p.RecommendedOrderCost > 0 ? p.RecommendedOrderCost : (p.DailyVelocity * p.UnitCost * 30))
                .ToList();

            payload.DeadStock = payload.Products
                .Where(p => p.QOH > 0 && p.UnitsSold90 == 0)
                .OrderByDescending(p => p.CostValue)
                .ToList();

            payload.FastMovers = payload.Products
                .Where(p => p.UnitsSold30 > 0)
                .OrderByDescending(p => p.Revenue30)
                .Take(100)
                .ToList();

            // Queues travel to the UI as ordered ProductCode lists (see DashboardPayload): the
            // rows themselves are already in Products, so repeating them inflated the payload 2.5x.
            payload.NegativeStockCodes = payload.NegativeStock.Select(p => p.ProductCode).ToList();
            payload.StockoutCodes = payload.Stockout.Select(p => p.ProductCode).ToList();
            payload.ReorderCodes = payload.Reorder.Select(p => p.ProductCode).ToList();
            payload.DeadStockCodes = payload.DeadStock.Select(p => p.ProductCode).ToList();
            payload.FastMoverCodes = payload.FastMovers.Select(p => p.ProductCode).ToList();

            // Aggregate Supplier/Vendor summaries from reorder recommendations
            payload.Vendors = payload.Reorder
                .GroupBy(p => new { p.VendorID, p.VendorName, p.VendorContact, p.VendorPhone, p.VendorEmail })
                .Select(g => new VendorSummary
                {
                    VendorID = g.Key.VendorID,
                    VendorName = string.IsNullOrWhiteSpace(g.Key.VendorName) ? "(unassigned)" : g.Key.VendorName,
                    Contact = g.Key.VendorContact,
                    Phone = g.Key.VendorPhone,
                    Email = g.Key.VendorEmail,
                    ReorderItemCount = g.Count(),
                    TotalOrderUnits = g.Sum(x => x.SuggestedDynamicOrderQty > 0 ? x.SuggestedDynamicOrderQty : x.SuggestedOrderQty),
                    TotalOrderCost = g.Sum(x => x.RecommendedOrderCost),
                    TotalRetailValue = g.Sum(x => x.RecommendedOrderQty * x.UnitRetail)
                })
                .OrderByDescending(v => v.TotalOrderCost)
                .ToList();

            payload.Health = InventoryHealthCalculator.Build(payload);
            try
            {
                payload.Trends = await _snapshotStore.RecordAndLoadAsync(payload, cancellationToken);
            }
            catch (Exception snapshotException) when (snapshotException is not OperationCanceledException)
            {
                _logger.LogWarning(snapshotException, "Historical inventory snapshot could not be saved.");
                payload.Warning = string.IsNullOrWhiteSpace(payload.Warning)
                    ? "Current data loaded, but historical trend storage was unavailable."
                    : payload.Warning + " Historical trend storage was unavailable.";
            }
            try
            {
                payload.PurchaseOrders = (await _purchaseOrderStore.LoadAsync(
                    payload.Server, payload.Database, cancellationToken)).ToList();
            }
            catch (Exception purchaseOrderException) when (purchaseOrderException is not OperationCanceledException)
            {
                _logger.LogWarning(purchaseOrderException, "Local purchase-order history could not be loaded.");
                payload.Warning = string.IsNullOrWhiteSpace(payload.Warning)
                    ? "Current data loaded, but local purchase-order history was unavailable."
                    : payload.Warning + " Local purchase-order history was unavailable.";
            }

            stopwatch.Stop();
            _logger.LogInformation(
                "Refresh completed in {ElapsedMs} ms. Products={Products}, Departments={Departments}, Vendors={Vendors}, " +
                "Negative={Negative}, Stockout={Stockout}, Reorder={Reorder}, DeadStock={DeadStock}, Units={Units}, " +
                "Cost={Cost}, Retail={Retail}, Sales30={Sales30}",
                stopwatch.ElapsedMilliseconds,
                payload.Products.Count, payload.Departments.Count, payload.Vendors.Count,
                payload.NegativeStock.Count, payload.Stockout.Count, payload.Reorder.Count, payload.DeadStock.Count,
                payload.Kpi.UnitsOnHand, payload.Kpi.CostValue, payload.Kpi.RetailValue, payload.Kpi.SalesRevenue30);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _logger.LogError(ex,
                "Refresh failed after {ElapsedMs} ms against {Server}/{Database}",
                stopwatch.ElapsedMilliseconds, _config.Connection.Server, _config.Connection.Database);
            payload.Error = ex.Message;
            payload.Kpi.HasData = false;
        }

        return payload;
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(
        ConnectionSettingsInput input,
        CancellationToken cancellationToken = default)
    {
        var server = input.Server.Trim();
        var database = input.Database.Trim();
        var timer = Stopwatch.StartNew();

        var settings = new DatabaseSettings
        {
            Server = server,
            Database = database,
            UserName = input.User.Trim(),
            // The settings form intentionally leaves the password blank when the user is only
            // changing the server/database. Reuse the stored secret for the connectivity probe;
            // SaveConnection applies the same preservation rule after a successful probe.
            Password = input.IntegratedSecurity
                ? ""
                : string.IsNullOrEmpty(input.Password)
                    ? Environment.GetEnvironmentVariable("INVENTORY_DB_PASSWORD") ?? _config.Connection.Password
                    : input.Password,
            AuthenticationMode = input.IntegratedSecurity
                ? DatabaseAuthenticationMode.Windows
                : DatabaseAuthenticationMode.SqlServer
        };

        var test = await _connectionTester.TestAsync(
            settings,
            Math.Clamp(_config.Connection.CommandTimeoutSeconds, 5, 30),
            cancellationToken);
        timer.Stop();

        return new ConnectionTestResult
        {
            Success = test.Success,
            Server = test.Server ?? server,
            Database = test.Database ?? database,
            ElapsedMilliseconds = timer.ElapsedMilliseconds,
            Error = test.Success ? null : test.Message
        };
    }

    public Task SaveGovernanceAsync(GovernanceAnnotationInput input, CancellationToken cancellationToken = default)
        => _governanceStore.SaveAsync(_config.Connection.Server, _config.Connection.Database, input, cancellationToken);

    public Task SaveExpiryActionAsync(ExpiryActionInput input, CancellationToken cancellationToken = default)
        => _expiryActionStore.SaveAsync(_config.Connection.Server, _config.Connection.Database, input, cancellationToken);

    public async Task<PurchaseOrderDraft> SavePurchaseOrderAsync(
        PurchaseOrderDraftInput input, string status, CancellationToken cancellationToken = default)
    {
        await VerifyPurchaseOrderCostsAsync(input, cancellationToken);
        return await _purchaseOrderStore.SaveAsync(
            _config.Connection.Server, _config.Connection.Database, input, status, cancellationToken);
    }

    /// <summary>
    /// Re-reads the per-unit cost of every ordered product from the database and rejects the save
    /// when a line no longer matches. The browser supplies the costs, so this is what stops a stale
    /// page (or a tampered message) from producing an approved purchase order at the wrong price.
    /// A database that cannot be reached is logged and skipped: the workpaper is local and the UI
    /// already reports the connectivity problem on refresh.
    /// </summary>
    private async Task VerifyPurchaseOrderCostsAsync(
        PurchaseOrderDraftInput input, CancellationToken cancellationToken)
    {
        var lines = input.Lines
            .Where(line => line.ProductCode > 0)
            .Select(line => new PricedLine(line.ProductCode, line.ProductName, line.UnitCost))
            .ToList();
        if (lines.Count == 0) return;

        var costs = new Dictionary<int, decimal>();
        try
        {
            await using var connection = new SqlConnection(_config.Connection.BuildConnectionString());
            await connection.OpenAsync(cancellationToken);
            await using (var isolation = CreateCommand("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;", connection))
                await isolation.ExecuteNonQueryAsync(cancellationToken);

            var parameters = new List<SqlParameter>();
            var placeholders = new List<string>();
            for (var i = 0; i < lines.Count; i++)
            {
                var name = "@code" + i;
                placeholders.Add(name);
                parameters.Add(new SqlParameter(name, System.Data.SqlDbType.Int) { Value = lines[i].ProductCode });
            }

            var sql = $"""
                SELECT p.ProductCode, {InventorySql.UnitCost} AS UnitCost
                FROM tblproducts p
                WHERE p.ProductCode IN ({string.Join(", ", placeholders)});
                """;

            await using var command = CreateCommand(sql, connection);
            command.Parameters.AddRange(parameters.ToArray());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (reader.IsDBNull(0) || reader.IsDBNull(1)) continue;
                costs[Convert.ToInt32(reader.GetValue(0))] = Convert.ToDecimal(reader.GetValue(1));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Purchase-order cost verification was skipped because the product costs could not be read.");
            return;
        }

        var problem = PurchaseOrderCostValidator.Validate(lines, costs);
        if (problem is not null)
        {
            _logger.LogWarning("Purchase order rejected during cost verification: {Problem}", problem);
            throw new InvalidOperationException(problem);
        }
    }

    public Task<PurchaseOrderDraft> UpdatePurchaseOrderStatusAsync(
        PurchaseOrderStatusInput input, CancellationToken cancellationToken = default)
        => _purchaseOrderStore.UpdateStatusAsync(
            _config.Connection.Server, _config.Connection.Database, input.Reference, input.Status, cancellationToken);

    private SqlCommand CreateCommand(string sql, SqlConnection connection)
        => new(sql, connection)
        {
            CommandTimeout = Math.Clamp(_config.Connection.CommandTimeoutSeconds, 5, 300)
        };

    private async Task<KpiData> LoadKpiAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH MaxD AS (
                SELECT ISNULL(MAX(InvoiceDate), GETDATE()) AS MaxDate FROM tblInvoices
            ),
            Sales30 AS (
                SELECT
                    SUM(d.Quantity) AS SalesUnits,
                    SUM(d.Quantity * d.PricePerUnit) AS SalesRev,
                    SUM(d.Quantity * (d.PricePerUnit - d.CostPerUnit)) AS SalesMargin
                FROM tblInvoiceDetails d
                INNER JOIN tblInvoices i ON i.InvoiceID = d.InvoiceID
                CROSS JOIN MaxD m
                WHERE i.InvoiceDate >= DATEADD(day, -30, m.MaxDate) AND d.ProductCode IS NOT NULL
            ),
            prod AS (
                SELECT
                    p.QuantityOnHand AS QOH,
                    {InventorySql.CostValue} AS CostValue,
                    {InventorySql.RetailValue} AS RetailValue
                FROM tblproducts p
                WHERE {LiveFilter()}
            )
            SELECT
                COUNT(*) AS ProductCount,
                SUM(CASE WHEN p.QOH > 0 THEN 1 ELSE 0 END) AS ProductsWithStock,
                SUM(p.QOH) AS UnitsOnHand,
                SUM(p.CostValue) AS CostValue,
                SUM(p.RetailValue) AS RetailValue,
                SUM(p.RetailValue) - SUM(p.CostValue) AS GrossMargin,
                (SELECT ISNULL(SalesUnits, 0) FROM Sales30) AS SalesUnits30,
                (SELECT ISNULL(SalesRev, 0) FROM Sales30) AS SalesRev30,
                (SELECT ISNULL(SalesMargin, 0) FROM Sales30) AS SalesMargin30,
                (SELECT MaxDate FROM MaxD) AS DataAsOf
            FROM prod p;
            """;

        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var cost = reader.IsDBNull(3) ? 0 : Convert.ToDecimal(reader.GetValue(3));
        var retail = reader.IsDBNull(4) ? 0 : Convert.ToDecimal(reader.GetValue(4));
        var salesRev = reader.IsDBNull(7) ? 0 : Convert.ToDecimal(reader.GetValue(7));
        var salesProfit = reader.IsDBNull(8) ? 0 : Convert.ToDecimal(reader.GetValue(8));

        return new KpiData
        {
            ProductCount = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
            ProductsWithStock = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
            UnitsOnHand = reader.IsDBNull(2) ? 0 : Convert.ToInt64(reader.GetValue(2)),
            CostValue = cost,
            RetailValue = retail,
            GrossMargin = reader.IsDBNull(5) ? 0 : Convert.ToDecimal(reader.GetValue(5)),
            SalesUnits30 = reader.IsDBNull(6) ? 0 : Convert.ToInt64(reader.GetValue(6)),
            SalesRevenue30 = salesRev,
            SalesGrossProfit30 = salesProfit,
            SalesMarginPct30 = salesRev == 0 ? 0 : salesProfit / salesRev,
            DataAsOf = reader.IsDBNull(9) ? default : Convert.ToDateTime(reader.GetValue(9))
        };
    }

    private async Task<List<DeptValue>> LoadDepartmentsAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH MaxD AS (
                SELECT ISNULL(MAX(InvoiceDate), GETDATE()) AS MaxDate FROM tblInvoices
            ),
            dept AS (
                SELECT DepartmentID, MIN(DepartmentName) AS DepartmentName
                FROM tblDepartments
                GROUP BY DepartmentID
            ),
            Sales30 AS (
                SELECT
                    d.ProductCode,
                    SUM(d.Quantity) AS UnitsSold30,
                    SUM(d.Quantity * d.PricePerUnit) AS Revenue30,
                    SUM(d.Quantity * (d.PricePerUnit - d.CostPerUnit)) AS Margin30
                FROM tblInvoiceDetails d
                INNER JOIN tblInvoices i ON i.InvoiceID = d.InvoiceID
                CROSS JOIN MaxD m
                WHERE i.InvoiceDate >= DATEADD(day, -30, m.MaxDate) AND d.ProductCode IS NOT NULL
                GROUP BY d.ProductCode
            )
            SELECT
                COALESCE(d.DepartmentName, '(none)') AS DepartmentName,
                COUNT(p.ProductID) AS Products,
                SUM(p.QuantityOnHand) AS UnitsOnHand,
                SUM({InventorySql.CostValue}) AS CostValue,
                SUM({InventorySql.RetailValue}) AS RetailValue,
                SUM(CASE WHEN p.QuantityOnHand < 0 THEN 1 ELSE 0 END) AS NegativeItems,
                SUM(CASE WHEN p.QuantityOnHand = 0 THEN 1 ELSE 0 END) AS StockoutItems,
                SUM(CASE WHEN p.QuantityOnHand >= 0 AND ISNULL(p.MinimumStock, 0) > 0
                              AND p.QuantityOnHand <= p.MinimumStock THEN 1 ELSE 0 END) AS ReorderItems,
                ISNULL(SUM(s30.Revenue30), 0) AS SalesRevenue30,
                ISNULL(SUM(s30.Margin30), 0) AS SalesProfit30,
                ISNULL(SUM(s30.UnitsSold30), 0) AS SalesUnits30
            FROM tblproducts p
            LEFT JOIN dept d ON d.DepartmentID = p.DepartmentID
            LEFT JOIN Sales30 s30 ON s30.ProductCode = p.ProductCode
            WHERE {LiveFilter()}
            GROUP BY d.DepartmentName
            ORDER BY CostValue DESC;
            """;

        var rows = new List<DeptValue>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var cost = reader.IsDBNull(3) ? 0 : Convert.ToDecimal(reader.GetValue(3));
            var retail = reader.IsDBNull(4) ? 0 : Convert.ToDecimal(reader.GetValue(4));
            rows.Add(new DeptValue
            {
                Department = reader.GetString(0).Trim(),
                Products = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
                UnitsOnHand = reader.IsDBNull(2) ? 0 : Convert.ToInt64(reader.GetValue(2)),
                CostValue = cost,
                RetailValue = retail,
                GrossMargin = retail - cost,
                MarginPct = cost == 0 ? 0 : (retail - cost) / cost,
                NegativeItems = reader.IsDBNull(5) ? 0 : Convert.ToInt32(reader.GetValue(5)),
                StockoutItems = reader.IsDBNull(6) ? 0 : Convert.ToInt32(reader.GetValue(6)),
                ReorderItems = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7)),
                SalesRevenue30 = reader.IsDBNull(8) ? 0 : Convert.ToDecimal(reader.GetValue(8)),
                SalesProfit30 = reader.IsDBNull(9) ? 0 : Convert.ToDecimal(reader.GetValue(9)),
                SalesUnits30 = reader.IsDBNull(10) ? 0 : Convert.ToInt64(reader.GetValue(10))
            });
        }

        return rows;
    }

    private async Task<List<ProductRow>> LoadAllProductsWithVelocityAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH MaxD AS (
                SELECT ISNULL(MAX(InvoiceDate), GETDATE()) AS MaxDate FROM tblInvoices
            ),
            Sales30 AS (
                SELECT
                    d.ProductCode,
                    SUM(d.Quantity) AS UnitsSold30,
                    SUM(d.Quantity * d.PricePerUnit) AS Revenue30,
                    SUM(d.Quantity * (d.PricePerUnit - d.CostPerUnit)) AS Margin30
                FROM tblInvoiceDetails d
                INNER JOIN tblInvoices i ON i.InvoiceID = d.InvoiceID
                CROSS JOIN MaxD m
                WHERE i.InvoiceDate >= DATEADD(day, -30, m.MaxDate) AND d.ProductCode IS NOT NULL
                GROUP BY d.ProductCode
            ),
            Sales90 AS (
                SELECT
                    d.ProductCode,
                    SUM(d.Quantity) AS UnitsSold90,
                    SUM(d.Quantity * d.PricePerUnit) AS Revenue90
                FROM tblInvoiceDetails d
                INNER JOIN tblInvoices i ON i.InvoiceID = d.InvoiceID
                CROSS JOIN MaxD m
                WHERE i.InvoiceDate >= DATEADD(day, -90, m.MaxDate) AND d.ProductCode IS NOT NULL
                GROUP BY d.ProductCode
            ),
            Barcodes AS (
                SELECT ProductCode, MIN(Barcode) AS Barcode
                FROM tblBarcode
                WHERE Deleted = 0
                GROUP BY ProductCode
            ),
            dept AS (
                SELECT DepartmentID, MIN(DepartmentName) AS DepartmentName
                FROM tblDepartments
                GROUP BY DepartmentID
            )
            SELECT
                p.ProductCode,
                p.ProductName,
                COALESCE(d.DepartmentName, '(none)') AS DepartmentName,
                COALESCE(b.Barcode, '') AS Barcode,
                ISNULL(p.VendorID, 0) AS VendorID,
                COALESCE(v.VendoRName, '(unassigned)') AS VendorName,
                COALESCE(v.Contact, '') AS VendorContact,
                COALESCE(v.Telephone1, '') AS VendorPhone,
                COALESCE(v.VendorEmail, '') AS VendorEmail,
                ISNULL(p.PurchaseByQty, 0) AS PurchaseByQty,
                ISNULL(p.QuantityonPurchaseOrders, 0) AS QuantityOnPO,
                ISNULL(p.StockingUM, 0) AS StockingUM,
                ISNULL(p.QuantityOnHand, 0) AS QOH,
                ISNULL(p.MinimumStock, 0) AS MinStock,
                ISNULL(p.ReorderQuantity, 0) AS ReorderQty,
                CASE WHEN p.QuantityOnHand < 0 THEN 'NEGATIVE'
                     WHEN p.QuantityOnHand = 0 THEN 'OUT'
                     WHEN ISNULL(p.MinimumStock, 0) > 0 AND p.QuantityOnHand <= p.MinimumStock THEN 'REORDER'
                     ELSE 'OK' END AS Status,
                {InventorySql.CostValue} AS CostValue,
                {InventorySql.RetailValue} AS RetailValue,
                {InventorySql.UnitCost} AS UnitCost,
                {InventorySql.UnitRetail} AS UnitRetail,
                {InventorySql.SuggestedOrderQty} AS SuggestedOrderQty,
                ({InventorySql.SuggestedOrderQty}) * ({InventorySql.UnitCost}) AS SuggestedOrderCost,
                ({InventorySql.SuggestedOrderQty}) * ({InventorySql.UnitRetail}) AS SuggestedRetailValue,
                ISNULL(s30.UnitsSold30, 0) AS UnitsSold30,
                ISNULL(s30.Revenue30, 0) AS Revenue30,
                ISNULL(s30.Margin30, 0) AS Margin30,
                ISNULL(s90.UnitsSold90, 0) AS UnitsSold90,
                ISNULL(s90.Revenue90, 0) AS Revenue90
            FROM tblproducts p
            LEFT JOIN dept d ON d.DepartmentID = p.DepartmentID
            LEFT JOIN tblVendors v ON v.VendorID = p.VendorID
            LEFT JOIN Barcodes b ON b.ProductCode = p.ProductCode
            LEFT JOIN Sales30 s30 ON s30.ProductCode = p.ProductCode
            LEFT JOIN Sales90 s90 ON s90.ProductCode = p.ProductCode
            WHERE {LiveFilter()}
            ORDER BY COALESCE(d.DepartmentName, '(none)') ASC, p.ProductName ASC;
            """;

        var rows = new List<ProductRow>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ProductRow
            {
                ProductCode = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                ProductName = reader.IsDBNull(1) ? "" : reader.GetString(1).Trim(),
                Department = reader.GetString(2).Trim(),
                Barcode = reader.IsDBNull(3) ? "" : reader.GetString(3).Trim(),
                VendorID = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4)),
                VendorName = reader.IsDBNull(5) ? "" : reader.GetString(5).Trim(),
                VendorContact = reader.IsDBNull(6) ? "" : reader.GetString(6).Trim(),
                VendorPhone = reader.IsDBNull(7) ? "" : reader.GetString(7).Trim(),
                VendorEmail = reader.IsDBNull(8) ? "" : reader.GetString(8).Trim(),
                PurchaseByQty = reader.IsDBNull(9) ? 0 : Convert.ToInt32(reader.GetValue(9)),
                QuantityOnPO = reader.IsDBNull(10) ? 0 : Convert.ToInt32(reader.GetValue(10)),
                StockingUM = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader.GetValue(11)),
                QOH = reader.IsDBNull(12) ? 0 : Convert.ToInt32(reader.GetValue(12)),
                MinStock = reader.IsDBNull(13) ? 0 : Convert.ToInt32(reader.GetValue(13)),
                ReorderQty = reader.IsDBNull(14) ? 0 : Convert.ToInt32(reader.GetValue(14)),
                Status = reader.GetString(15),
                CostValue = reader.IsDBNull(16) ? 0 : Convert.ToDecimal(reader.GetValue(16)),
                RetailValue = reader.IsDBNull(17) ? 0 : Convert.ToDecimal(reader.GetValue(17)),
                UnitCost = reader.IsDBNull(18) ? 0 : Convert.ToDecimal(reader.GetValue(18)),
                UnitRetail = reader.IsDBNull(19) ? 0 : Convert.ToDecimal(reader.GetValue(19)),
                SuggestedOrderQty = reader.IsDBNull(20) ? 0 : Convert.ToInt32(reader.GetValue(20)),
                SuggestedOrderCost = reader.IsDBNull(21) ? 0 : Convert.ToDecimal(reader.GetValue(21)),
                SuggestedRetailValue = reader.IsDBNull(22) ? 0 : Convert.ToDecimal(reader.GetValue(22)),
                UnitsSold30 = reader.IsDBNull(23) ? 0 : Convert.ToInt32(reader.GetValue(23)),
                Revenue30 = reader.IsDBNull(24) ? 0 : Convert.ToDecimal(reader.GetValue(24)),
                GrossProfit30 = reader.IsDBNull(25) ? 0 : Convert.ToDecimal(reader.GetValue(25)),
                UnitsSold90 = reader.IsDBNull(26) ? 0 : Convert.ToInt32(reader.GetValue(26)),
                Revenue90 = reader.IsDBNull(27) ? 0 : Convert.ToDecimal(reader.GetValue(27))
            });
        }

        return rows;
    }

    private async Task<List<SupplierPerformanceRow>> LoadSupplierPerformanceAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH ReceiptByPo AS (
                SELECT
                    PoNo,
                    COUNT(*) AS ReceiptCount,
                    MAX(PDate) AS LastReceiptDate,
                    SUM(ISNULL(PurchCost, 0)) AS ReceivedValue
                FROM dbo.tblReceivedPurchase
                WHERE PoNo IS NOT NULL AND PoNo > 0
                GROUP BY PoNo
            )
            SELECT
                ISNULL(po.VendorID, 0) AS VendorID,
                COALESCE(v.VendoRName, '(unassigned)') AS VendorName,
                COUNT(*) AS PurchaseOrderCount,
                SUM(ISNULL(r.ReceiptCount, 0)) AS ReceiptCount,
                SUM(CASE WHEN r.PoNo IS NULL THEN 0 ELSE 1 END) AS OrdersWithReceipts,
                SUM(ISNULL(po.poTotalVi, 0)) AS OrderedValue,
                SUM(ISNULL(r.ReceivedValue, 0)) AS ReceivedValue,
                MAX(r.LastReceiptDate) AS LastReceiptDate
            FROM dbo.tblPurchaseOrders po
            LEFT JOIN dbo.tblVendors v ON v.VendorID = po.VendorID
            LEFT JOIN ReceiptByPo r ON r.PoNo = po.PoNo
            GROUP BY po.VendorID, v.VendoRName
            ORDER BY OrderedValue DESC, VendorName ASC;
            """;

        var rows = new List<SupplierPerformanceRow>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new SupplierPerformanceRow
            {
                VendorID = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                VendorName = reader.IsDBNull(1) ? "(unassigned)" : reader.GetString(1).Trim(),
                PurchaseOrderCount = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2)),
                ReceiptCount = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3)),
                OrdersWithReceipts = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4)),
                OrderedValue = reader.IsDBNull(5) ? 0 : Convert.ToDecimal(reader.GetValue(5)),
                ReceivedValue = reader.IsDBNull(6) ? 0 : Convert.ToDecimal(reader.GetValue(6)),
                LastReceiptDate = reader.IsDBNull(7) ? null : Convert.ToDateTime(reader.GetValue(7))
            });
        }

        return rows;
    }

    private async Task<ReceiptLinkageSummary> LoadReceiptLinkageAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH KnownPo AS (
                SELECT DISTINCT PoNo
                FROM dbo.tblPurchaseOrders
                WHERE PoNo IS NOT NULL AND PoNo > 0
            )
            SELECT
                COUNT(*) AS TotalReceiptCount,
                SUM(CASE WHEN k.PoNo IS NOT NULL THEN 1 ELSE 0 END) AS LinkedReceiptCount,
                SUM(CASE WHEN k.PoNo IS NULL THEN 1 ELSE 0 END) AS UnlinkedReceiptCount,
                SUM(CASE WHEN k.PoNo IS NULL THEN ISNULL(rp.PurchCost, 0) ELSE 0 END) AS UnlinkedReceiptValue,
                MAX(CASE WHEN k.PoNo IS NULL THEN rp.PDate ELSE NULL END) AS LastUnlinkedReceiptDate
            FROM dbo.tblReceivedPurchase rp
            LEFT JOIN KnownPo k ON k.PoNo = rp.PoNo;
            """;

        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return new ReceiptLinkageSummary();
        return new ReceiptLinkageSummary
        {
            TotalReceiptCount = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
            LinkedReceiptCount = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
            UnlinkedReceiptCount = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2)),
            UnlinkedReceiptValue = reader.IsDBNull(3) ? 0 : Convert.ToDecimal(reader.GetValue(3)),
            LastUnlinkedReceiptDate = reader.IsDBNull(4) ? null : Convert.ToDateTime(reader.GetValue(4))
        };
    }

    private async Task<List<ReceiptExceptionRow>> LoadReceiptExceptionsAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH KnownPo AS (
                SELECT DISTINCT PoNo
                FROM dbo.tblPurchaseOrders
                WHERE PoNo IS NOT NULL AND PoNo > 0
            )
            SELECT TOP (100)
                rp.ID,
                rp.PDate,
                rp.VendorID,
                rp.VendorName,
                rp.InvoiceNo,
                rp.NoItems,
                ISNULL(rp.PurchCost, 0) AS PurchaseValue,
                ISNULL(rp.PoNo, 0) AS LegacyPoNumber
            FROM dbo.tblReceivedPurchase rp
            LEFT JOIN KnownPo k ON k.PoNo = rp.PoNo
            WHERE k.PoNo IS NULL
            ORDER BY rp.PDate DESC, rp.ID DESC;
            """;

        var rows = new List<ReceiptExceptionRow>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ReceiptExceptionRow
            {
                ReceiptID = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                ReceiptDate = reader.IsDBNull(1) ? DateTime.MinValue : Convert.ToDateTime(reader.GetValue(1)),
                VendorID = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2)),
                VendorName = reader.IsDBNull(3) ? "(unassigned)" : reader.GetString(3).Trim(),
                InvoiceNumber = reader.IsDBNull(4) ? 0 : Convert.ToDecimal(reader.GetValue(4)),
                ItemCount = reader.IsDBNull(5) ? 0 : Convert.ToInt32(reader.GetValue(5)),
                PurchaseValue = reader.IsDBNull(6) ? 0 : Convert.ToDecimal(reader.GetValue(6)),
                LegacyPoNumber = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7))
            });
        }

        return rows;
    }

    private async Task<List<PosPurchaseOrderRow>> LoadPosPurchaseOrdersAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            WITH ReceiptByPo AS (
                SELECT PoNo, COUNT(*) AS ReceiptCount, MAX(PDate) AS LastReceiptDate
                FROM dbo.tblReceivedPurchase
                WHERE PoNo IS NOT NULL AND PoNo > 0
                GROUP BY PoNo
            )
            SELECT TOP (100)
                po.PorderID, ISNULL(po.PoNo, 0), COALESCE(po.PoRefNo, ''),
                COALESCE(v.VendoRName, '(unassigned)'), po.PoDate, po.RequiredByDate,
                ISNULL(po.poTotalVi, 0), ISNULL(r.ReceiptCount, 0), r.LastReceiptDate
            FROM dbo.tblPurchaseOrders po
            LEFT JOIN dbo.tblVendors v ON v.VendorID = po.VendorID
            LEFT JOIN ReceiptByPo r ON r.PoNo = po.PoNo
            ORDER BY po.PoDate DESC, po.PorderID DESC;
            """;

        var rows = new List<PosPurchaseOrderRow>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new PosPurchaseOrderRow
            {
                PorderID = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                LegacyPoNumber = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
                Reference = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim(),
                VendorName = reader.IsDBNull(3) ? "(unassigned)" : reader.GetString(3).Trim(),
                OrderDate = reader.IsDBNull(4) ? null : Convert.ToDateTime(reader.GetValue(4)),
                RequiredByDate = reader.IsDBNull(5) ? null : Convert.ToDateTime(reader.GetValue(5)),
                OrderedValue = reader.IsDBNull(6) ? 0 : Convert.ToDecimal(reader.GetValue(6)),
                ReceiptCount = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7)),
                LastReceiptDate = reader.IsDBNull(8) ? null : Convert.ToDateTime(reader.GetValue(8))
            });
        }

        return rows;
    }

    private async Task<ExpiryDataQuality> LoadExpiryQualityAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                COUNT(*) AS ActiveExpiryRows,
                SUM(CASE WHEN e.ExpiryDate >= CONVERT(date, GETDATE()) THEN 1 ELSE 0 END) AS ValidFutureRows,
                SUM(CASE WHEN e.ExpiryDate IS NOT NULL AND e.ExpiryDate < '2000-01-01' THEN 1 ELSE 0 END) AS HistoricalRows,
                SUM(CASE WHEN e.ExpiryDate IS NULL THEN 1 ELSE 0 END) AS MissingDateRows,
                SUM(CASE WHEN ISNULL(e.Expired, 0) = 1 THEN 1 ELSE 0 END) AS FlaggedExpiredRows
            FROM dbo.tblExpiryProducts e
            WHERE ISNULL(e.Disabled, 0) = 0;
            """;

        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return new ExpiryDataQuality();
        return new ExpiryDataQuality
        {
            ActiveExpiryRows = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
            ValidFutureRows = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
            HistoricalRows = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2)),
            MissingDateRows = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3)),
            FlaggedExpiredRows = reader.IsDBNull(4) ? 0 : Convert.ToInt32(reader.GetValue(4))
        };
    }

    private async Task<List<ExpiryRiskRow>> LoadExpiryRisksAsync(
        SqlConnection connection,
        CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH MaxD AS (
                SELECT ISNULL(MAX(InvoiceDate), GETDATE()) AS MaxDate FROM dbo.tblInvoices
            ),
            Sales30 AS (
                SELECT d.ProductCode, SUM(d.Quantity) AS UnitsSold30
                FROM dbo.tblInvoiceDetails d
                INNER JOIN dbo.tblInvoices i ON i.InvoiceID = d.InvoiceID
                CROSS JOIN MaxD m
                WHERE i.InvoiceDate >= DATEADD(day, -30, m.MaxDate) AND d.ProductCode IS NOT NULL
                GROUP BY d.ProductCode
            )
            SELECT TOP (250)
                e.ID,
                e.ProductCode,
                COALESCE(p.ProductName, '(unknown product)') AS ProductName,
                COALESCE(d.DepartmentName, '(none)') AS DepartmentName,
                COALESCE(v.VendoRName, '(unassigned)') AS VendorName,
                e.ExpiryDate,
                DATEDIFF(day, CONVERT(date, GETDATE()), CONVERT(date, e.ExpiryDate)) AS DaysToExpiry,
                ISNULL(p.QuantityOnHand, 0) AS QuantityOnHand,
                ISNULL(s30.UnitsSold30, 0) AS UnitsSold30,
                CASE WHEN ISNULL(s30.UnitsSold30, 0) > 0
                     THEN CEILING(ISNULL(p.QuantityOnHand, 0) / (s30.UnitsSold30 / 30.0)) ELSE NULL END AS EstimatedSellThroughDays,
                {InventorySql.UnitCost} AS UnitCost,
                CASE WHEN ISNULL(p.QuantityOnHand, 0) > 0
                     THEN {InventorySql.CostValue} ELSE 0 END AS CostValue,
                CASE WHEN DATEDIFF(day, CONVERT(date, GETDATE()), CONVERT(date, e.ExpiryDate)) <= 30 THEN 'URGENT'
                     WHEN DATEDIFF(day, CONVERT(date, GETDATE()), CONVERT(date, e.ExpiryDate)) <= 90 THEN 'NEAR_TERM'
                     ELSE 'PLAN' END AS RiskBand,
                CASE WHEN ISNULL(s30.UnitsSold30, 0) = 0 THEN 'NO_RECENT_DEMAND'
                     WHEN CEILING(ISNULL(p.QuantityOnHand, 0) / (s30.UnitsSold30 / 30.0)) <= DATEDIFF(day, CONVERT(date, GETDATE()), CONVERT(date, e.ExpiryDate)) THEN 'LIKELY_TO_SELL'
                     ELSE 'SELL_THROUGH_RISK' END AS SellThroughStatus
            FROM dbo.tblExpiryProducts e
            LEFT JOIN dbo.tblProducts p ON p.ProductCode = e.ProductCode
            LEFT JOIN dbo.tblVendors v ON v.VendorID = COALESCE(e.VendorID, p.VendorID)
            LEFT JOIN dbo.tblDepartments d ON d.DepartmentID = p.DepartmentID
            LEFT JOIN Sales30 s30 ON s30.ProductCode = e.ProductCode
            WHERE ISNULL(e.Disabled, 0) = 0
              AND e.ExpiryDate >= CONVERT(date, GETDATE())
              AND ISNULL(p.Inactive, 0) = 0
              AND ISNULL(p.QuantityOnHand, 0) > 0
            ORDER BY DaysToExpiry ASC, CostValue DESC, e.ProductCode ASC;
            """;

        var rows = new List<ExpiryRiskRow>();
        await using var command = CreateCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ExpiryRiskRow
            {
                RecordID = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                ProductCode = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
                ProductName = reader.IsDBNull(2) ? "(unknown product)" : reader.GetString(2).Trim(),
                Department = reader.IsDBNull(3) ? "(none)" : reader.GetString(3).Trim(),
                VendorName = reader.IsDBNull(4) ? "(unassigned)" : reader.GetString(4).Trim(),
                ExpiryDate = reader.IsDBNull(5) ? DateTime.MinValue : Convert.ToDateTime(reader.GetValue(5)),
                DaysToExpiry = reader.IsDBNull(6) ? 0 : Convert.ToInt32(reader.GetValue(6)),
                QuantityOnHand = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7)),
                UnitsSold30 = reader.IsDBNull(8) ? 0 : Convert.ToInt32(reader.GetValue(8)),
                EstimatedSellThroughDays = reader.IsDBNull(9) ? null : Convert.ToInt32(reader.GetValue(9)),
                UnitCost = reader.IsDBNull(10) ? 0 : Convert.ToDecimal(reader.GetValue(10)),
                CostValue = reader.IsDBNull(11) ? 0 : Convert.ToDecimal(reader.GetValue(11)),
                RiskBand = reader.IsDBNull(12) ? "PLAN" : reader.GetString(12),
                SellThroughStatus = reader.IsDBNull(13) ? "NO_RECENT_DEMAND" : reader.GetString(13)
            });
        }

        return rows;
    }
}
