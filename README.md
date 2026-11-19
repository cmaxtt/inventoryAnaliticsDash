# Inventory Analytics Dashboard

Windows desktop inventory and supply-chain intelligence for a retail pharmacy POS. The dashboard combines live, read-only POS data with local planning workpapers for replenishment, purchasing, expiry follow-up, and exception governance.

> The application currently reads the POS database but does not write purchase orders, receipts, inventory quantities, product master data, vendor data, or expiry records back to POS.

## What the application provides

### Executive Overview

- Inventory cost and retail value
- Potential gross margin, shown as margin on retail value so it is directly comparable with the realized sales margin, with the markup on cost in the card detail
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

The queue is ranked by urgency (`RECONCILE_NEGATIVE`, `ORDER_NOW`, `ORDER_SOON`, `BELOW_MINIMUM`, then rows that are simply short of target cover) and the action column can be filtered, so a queue that covers most of the catalogue can still be worked top-down. Investment and retail opportunity totals use the recommended quantities shown in the plan, and the Replenishment capital KPI uses the same basis.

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

Exception queues support local ownership and reason annotations. The cycle-count view provides a print-ready audit sheet with department and risk filters, optional blind-count mode, and physical count fields. The sheet renders up to 500 rows at a time and states the total when the selection is larger; narrow the department or focus queue to print a complete sheet.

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

Then set the approved server, database, and authentication values. The configuration lives in `%LOCALAPPDATA%\InventoryDashboard\appsettings.json` — not next to the executable — so rebuilds, repairs, and read-only installs never lose it; a file left beside an older build is adopted automatically on first start. `appsettings.json` is git-ignored because it may contain a local database credential, and it is never copied into the build or publish output (only `appsettings.example.json` ships).

The database login should be a dedicated read-only account: `db_datareader` plus `VIEW DEFINITION` on each target database, and nothing else. Windows integrated security works too, but it then inherits whatever the signed-in Windows account can do — check that it is not `sysadmin` or `db_owner` before using it in production. A login whose password policy has expired cannot connect; rotate it deliberately rather than discovering it at refresh time.

The optional `Reporting.StaleDataWarningDays` setting (default 3) controls when the dashboard warns that the newest sale in the database is older than expected. The header always shows the sales-data date so an old target cannot pass for a current one.

The optional `Organization` section (`Name`, `Address`, `Phone`) supplies the buyer block printed on purchase orders and cycle count sheets. All three values default to blank, in which case the printed documents carry only their document title and the dashboard shows no company branding.

The application also supports an `INVENTORY_DB_PASSWORD` environment variable. When the password field in the settings form is blank, the application preserves the stored password or uses that environment value for the connection test and save operation.

The Database Settings form:

1. Validates server, database, and authentication inputs;
2. Tests the proposed connection before saving;
3. Never displays the stored password: the field starts blank and a blank value preserves it (the masked value exists only in the host process);
4. Saves the target to the per-user configuration and refreshes the dashboard after success;
5. Shows a diagnostics block — version, active target, configuration path, log folder, and data cache — for support calls;
6. Never writes credentials to local snapshot files or logs.

## Files the application writes

Everything the application persists lives under `%LOCALAPPDATA%\InventoryDashboard\`; nothing is written into the install folder, so the app can run from a read-only location.

| File | Contents |
|---|---|
| `appsettings.json` | Target, authentication mode, and the SQL credential when one is used |
| `payload\data.json` | The last refresh payload served to the dashboard (rebuilt on every refresh) |
| `snapshots.json` | One aggregate row per target per day, trimmed to 365 days |
| `purchase-orders.json`, `expiry-actions.json`, `governance.json` | Local planning workpapers |
| `logs\dashboard-*.log` | Refresh timings, row counts, target, and exceptions (14-day retention, no credentials) |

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

The current verification baseline is 104 passing tests, zero failures, and a successful JavaScript syntax check.

## Distribution packages

`tools\build-distribution.ps1` builds and verifies the release artifacts. Two packages are produced from the same source:

| Package | Use when |
|---|---|
| `InventoryDashboard-<version>-win-x64` | The workstation already has the .NET 10 Desktop Runtime |
| `InventoryDashboard-<version>-win-x64-selfcontained` | Recommended: self-contained single file, no .NET install needed |

Both still require the Microsoft Edge WebView2 Runtime (Evergreen) — it is a separate Microsoft component and is not bundled.

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-distribution.ps1
powershell -ExecutionPolicy Bypass -File tools\build-distribution.ps1 -Version 1.2.1 -SkipSelfContained
```

Output under `dist\`:

- the two package folders, each with `InventoryDashboard.exe`, `wwwroot\`, `appsettings.example.json`, and `README.md`;
- one `.zip` per package;
- `release-<version>.json` — version, git commit, build time, per-package executable version/size/SHA-256, and prerequisites;
- `SHA256SUMS.txt` — checksums for the archives.

The script fails the build rather than ship a bad package: it refuses to package an `appsettings.json`, a generated `data.json`, or a WebView2 profile folder, and it strips symbol files. The executable is not code-signed, so Windows SmartScreen warns on first run on a new machine; publish under a trusted path or sign the exe before wide distribution.

### Installing on a workstation

1. Copy or unzip a package to any folder the operator can read — `Program Files` is fine, because the application writes nothing there at run time.
2. Confirm the WebView2 Runtime is installed (the app shows an actionable message and exits if it is missing).
3. Run `InventoryDashboard.exe`. First start opens Database Settings; the configuration is written to `%LOCALAPPDATA%\InventoryDashboard\appsettings.json`. To put a shortcut on the desktop:

```powershell
$folder = 'C:\Apps\InventoryDashboard-1.2.0-win-x64'   # wherever you installed it
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut((Join-Path $env:USERPROFILE 'Desktop\Inventory Analytics Dashboard.lnk'))
$sc.TargetPath = (Join-Path $folder 'InventoryDashboard.exe')
$sc.WorkingDirectory = $folder
$sc.Description = 'Inventory Analytics Dashboard'
$sc.Save()
```
4. Verify the install: the dashboard refreshes, the header shows the target and the sales-data date, and Settings → Diagnostics shows the version, config path, log folder, and data cache.

### Verifying a build

```powershell
Get-FileHash .\dist\InventoryDashboard-1.2.0-win-x64.zip -Algorithm SHA256
Get-Content .\dist\SHA256SUMS.txt
```

The hash must match `SHA256SUMS.txt`, and the version in Settings → Diagnostics must match `release-<version>.json`.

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

This repository is an internal operational application. Database credentials, production connection strings, local workpapers, logs, and live POS exports must not be committed to source control.
