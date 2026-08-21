# Park View Drugs — Inventory Analytics Dashboard

Windows desktop inventory and supply-chain intelligence for Park View Drugs, Esperance, Trinidad. The dashboard combines live, read-only POS data with local planning workpapers for replenishment, purchasing, expiry follow-up, and exception governance.

> The application currently reads the POS database but does not write purchase orders, receipts, inventory quantities, product master data, vendor data, or expiry records back to POS.

## What the application provides

### Executive Overview

- Inventory cost and retail value
- Potential gross margin
- Recent sales and sold-unit KPIs
- Stock availability and risk summaries
- Management action brief
- Department capital and sales charts
- Historical trend cards from local aggregate snapshots
- Expiry data-quality summary

### Sales & Velocity

Product-level 30-day and 90-day sales, revenue, realized gross profit, daily run rate, stock cover, and velocity classification.

### Department Performance

Department-level inventory valuation, sales volume, profit, and interactive product drilldown with filtering, sorting, and pagination.

### Replenishment Plan

Demand-aware reorder recommendations using current on-hand inventory, open-order quantities, recent demand, minimum-stock information, lead-time assumptions, safety stock, target cover, projected stock-out date, recommended quantity, and estimated order cost.

Items locally classified as `DISCONTINUED` or `DO_NOT_REORDER` are excluded from the reorder queue.

The default planning values are:

- Lead time: 7 days
- Safety stock: 7 days
- Target cover: 30 days

These are planning assumptions, not supplier promises. Configure them in `appsettings.json` under `Replenishment` after confirming the business rules.

### Dead Stock & Stagnant Capital

Identifies products with positive on-hand inventory and no recent sales so users can investigate markdowns, returns, transfers, or master-data issues.

### Supplier purchase order (PO) generator

Creates a local purchasing workpaper from replenishment recommendations for one supplier at a time.

The builder supports:

- Include/exclude checkboxes for each proposed item
- Editable quantities with purchase-multiple increments
- All, selected, and unselected item views
- Select all or unselect all visible items
- Selected-first sorting
- Search, supplier, and department filters
- Selected-line totals for units, cost, and retail value
- Local draft saving and local approval
- CSV export and printable workpaper output
- Local PO history and manual status updates

Only selected rows with a positive quantity are saved, approved, exported, or printed. Local PO statuses do not mean that a POS PO was created or that a supplier accepted an order.

### Supplier scorecard and POS PO register

The Supplier PO view separates:

1. Local PO lifecycle summaries, based on manually maintained local statuses;
2. POS purchase orders, read from the legacy database;
3. Receipt coverage and unmatched receipt reconciliation.

The scorecard deliberately does not calculate delivery time, fill rate, late lines, price variance, or returns until a reliable POS PO-to-receipt relationship is confirmed.

### Expiry Risk

Ranks active, future-dated expiry records with positive on-hand inventory by days remaining and capital value.

- `URGENT`: 30 days or fewer
- `NEAR_TERM`: 31–90 days
- `PLAN`: more than 90 days

The view includes recent 30-day demand, estimated sell-through days, capital at risk, department/risk filters, action status, owners, due dates, notes, pagination, and filtered CSV export.

Expiry follow-up annotations are local and do not modify POS expiry or inventory rows.

### Inventory Exceptions and Cycle Count

Exception queues support local ownership and reason annotations. The cycle-count view provides a print-ready audit sheet with department and risk filters, optional blind-count mode, and physical count fields.

## Architecture

```text
SQL Server / POS database
          │ read-only parameterized queries
          ▼
InventoryService + domain calculations
          │
          ├── DashboardPayload → WebView2 HTML/CSS/JavaScript UI
          └── Local JSON workpapers under %LOCALAPPDATA%
```

Main components:

- `InventoryService.cs` — database reads, payload assembly, local workflow orchestration
- `InventorySql.cs` — SQL expressions and read-only query definitions
- `Models.cs` — dashboard and workflow contracts
- `Domain/InventoryHealthCalculator.cs` — deterministic replenishment and risk calculations
- `MainForm.cs` — WinForms shell, WebView2 bridge, settings and workflow handlers
- `wwwroot/index.html` — application layout and modal forms
- `wwwroot/app.js` — rendering, filtering, sorting, selection, export, and UI events
- `wwwroot/styles.css` — presentation and responsive layout
- `Program.cs` — dependency injection and application startup
- `AppConfig.cs` and database configuration classes — local connection settings and validation

## Local workpapers

The dashboard keeps operational annotations separate from POS:

| File | Contents |
|---|---|
| `%LOCALAPPDATA%\InventoryDashboard\snapshots.json` | Aggregate dashboard trend snapshots |
| `%LOCALAPPDATA%\InventoryDashboard\governance.json` | Exception classifications, owners, due dates, and notes |
| `%LOCALAPPDATA%\InventoryDashboard\purchase-orders.json` | Local PO drafts, lines, totals, and statuses |
| `%LOCALAPPDATA%\InventoryDashboard\expiry-actions.json` | Expiry action status, owner, due date, and notes |
| `%LOCALAPPDATA%\InventoryDashboard\logs\dashboard-*.log` | Structured rolling application logs |

These files contain local operational state and should be backed up if the workpapers are important. They are not a replacement for a shared purchasing or workflow system.

## Database configuration

Copy the example configuration:

```powershell
Copy-Item .\appsettings.example.json .\appsettings.json
```

Then set the approved server, database, and authentication values. `appsettings.json` is git-ignored because it may contain a local database credential.

The application also supports an `INVENTORY_DB_PASSWORD` environment variable. When the password field in the settings form is blank, the application preserves the stored password or uses that environment value for the connection test and save operation.

The Database Settings form:

1. Validates server, database, and authentication inputs;
2. Tests the proposed connection before saving;
3. Shows the stored password (masked) and preserves it when the password field is blank;
4. Saves the target locally and refreshes the dashboard after success;
5. Never writes credentials to local snapshot files or logs.

## Important database limitations

The current live inspection observed these legacy tables:

- `dbo.tblProducts`
- `dbo.tblVendors`
- `dbo.tblDepartments`
- `dbo.tblInvoices`
- `dbo.tblInvoiceDetails`
- `dbo.tblPurchaseOrders`
- `dbo.tblPurchaseOrdDetails`
- `dbo.tblReceivedPurchase`
- `dbo.tblReceivedPurchaseDetails`
- `dbo.tblExpiryProducts`

The current receipt linkage rule is `tblPurchaseOrders.PoNo = tblReceivedPurchase.PoNo` for positive PO numbers. The inspected database contained 1,821 receipt headers and zero links under that rule; recent receipt rows commonly contained `PoNo = 0`. Consequently, supplier delivery and fill-rate metrics are intentionally not fabricated.

Expiry data quality also requires attention. The inspected database contained 18,276 active expiry rows, including 45 historical-looking dates before 2000, while the source `Expired` flag was not populated for those rows. The dashboard surfaces this as data quality rather than treating those dates as trusted risk.

Do not infer the meaning of `PoNo`, `Status`, `ActiveYn`, `RequiredByDate`, `CancleByDate`, `Warning`, `Expired`, `QtyOrd`, `QuantityonPurchaseOrders`, or `PurchaseByQty` from their names alone. See [CodexUpgrade.md](CodexUpgrade.md) for the verified observations, assumptions, and business questions that need confirmation.

## Security and safety model

- POS access is read-only for the dashboard features documented here.
- SQL values are parameterized; values are not concatenated into query text.
- Credentials remain in local configuration or environment variables.
- Credentials are not written to snapshots, governance files, PO files, exports, or logs.
- Local approval and submission statuses do not perform POS writes.
- Receipt reconciliation is a read-only queue; it does not alter POS records.
- Automated verification does not physically print or execute destructive database maintenance.
- Existing legacy source is preserved; unrelated adjacent projects are not included in this repository’s application changes.

## Build and test from source

Requirements:

- Windows 10/11
- .NET 10 SDK
- Microsoft Edge WebView2 Runtime
- Access to the configured SQL Server for live dashboard data

Build:

```powershell
dotnet build .\InventoryDashboard.csproj --configuration Release
```

Test:

```powershell
dotnet test .\InventoryDashboard.slnx --configuration Release --no-restore --verbosity quiet
```

JavaScript syntax check:

```powershell
node --check .\wwwroot\app.js
```

Run during development:

```powershell
dotnet run --project .\InventoryDashboard.csproj --configuration Release
```

The current verification baseline is 84 passing tests, zero failures, and a successful JavaScript syntax check.

## Published Windows packages

### Framework-dependent package

The smaller package expects the .NET 10 Windows Desktop Runtime:

`dist\InventoryDashboard\InventoryDashboard.exe`

### Self-contained package

The recommended package includes the .NET runtime and is suitable for machines without .NET already installed:

`dist\InventoryDashboard-selfcontained\InventoryDashboard.exe`

Both packages include an embedded Park View Drugs application icon and a companion `InventoryDashboard.lnk` shortcut. Microsoft WebView2 Runtime is still required for the embedded browser interface.

To reproduce the self-contained package:

```powershell
dotnet publish .\InventoryDashboard.csproj `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  --output .\dist\InventoryDashboard-selfcontained
```

## Troubleshooting

### The app opens but the dashboard is blank

Confirm WebView2 Runtime is installed, then check the local rolling log under `%LOCALAPPDATA%\InventoryDashboard\logs`. Open Database Settings and test the connection again.

### The connection test fails

Confirm the server/database target, SQL authentication mode, firewall/network access, and the read-only login permissions. If changing only the target, leave the password blank to preserve the stored credential.

### The supplier scorecard shows no receipt coverage

This may be a data-linkage problem rather than an application failure. Review the unmatched receipt queue and confirm the official POS relationship between purchase orders and receipts before adding performance metrics.

### Expiry dates look incorrect

Review the Expiry data-quality panel. Historical-looking dates and source flags are intentionally not treated as reliable risk without confirmed business rules.

### The self-contained executable does not open

Confirm the target machine is Windows x64, WebView2 Runtime is installed, and the executable is launched from the published folder so its `wwwroot` and configuration files remain available.

## Project handoff

[CodexUpgrade.md](CodexUpgrade.md) is the detailed handoff document. It records:

- the complete refactor history;
- the reasons for each feature;
- local-versus-POS data boundaries;
- observed schema fields and live data findings;
- known assumptions and limitations;
- PO selection behavior;
- expiry calculations;
- future database and business-context questions.

Update that file when the meaning of a legacy field or workflow is confirmed. This prevents future changes from treating an inferred meaning as a verified requirement.

## License and operational note

This repository is an internal operational application for Park View Drugs. Database credentials, production connection strings, local workpapers, logs, and live POS exports must not be committed to source control.
