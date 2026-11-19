# Inventory Dashboard: Technical Audit and Professionalization Roadmap

**Prepared:** 5 August 2026  
**System reviewed:** Park View Drugs Inventory Dashboard  
**Live database verified:** `HPWIN11 / PVSQLDBN` (read-only validation)

## Executive assessment

The application now has a sound foundation for operational inventory reporting: a read-only .NET data layer, a responsive WebView2 dashboard, clear valuation rules, department analysis, replenishment planning, exception reporting, filters, and CSV export. The refactor replaces the previous Windows 7 desktop metaphor with a single management workspace designed for fast scanning and action.

The most important business issue is data quality, not presentation. The verified live snapshot contains:

| Measure | Current result | Management meaning |
|---|---:|---|
| Active, included products | 5,366 | Reporting population after existing exclusions |
| Negative-stock products | 379 | Requires count/receiving/sales reconciliation |
| Zero-stock products | 2,290 | High availability risk, but likely includes dormant master-data records |
| Products at/below a positive minimum | 1,699 | Actionable replenishment population |

The 2,290 stock-outs represent about 43% of the included product master. Before this becomes a purchasing list, management should distinguish active ranged products from obsolete, seasonal, supplier-discontinued, and never-stocked records. The 379 negative records directly distort inventory valuation and should be the first control priority.

## Refactor completed

### Reporting experience

- Replaced overlapping, draggable windows with four stable report areas: executive overview, department performance, replenishment plan, and inventory exceptions.
- Added a live management brief that turns inventory values into prioritized actions.
- Added working-capital concentration reporting by department.
- Added inventory-health KPIs for negative stock, stock-outs, reorder breaches, units on hand, replenishment investment, retail opportunity, and gross margin.
- Added product search and department filters to both replenishment and exception queues.
- Added CSV export for the current report and active filters.
- Added print-friendly styles for formal review meetings or PDF printing.
- Added configurable ISO currency labeling. Set `Reporting.CurrencyCode` to the accounting currency used by the database (for example `TTD` if the values are Trinidad and Tobago dollars).

### Data and business rules

- Corrected the actionable reorder definition. An item now enters the reorder queue only when it has a **positive minimum-stock setting** and quantity is at or below that minimum. This prevents every zero-quantity/zero-minimum master record from being presented as a purchase requirement.
- Added suggested order quantity: configured reorder quantity first, otherwise the quantity required to restore minimum stock.
- Added suggested order investment and retail opportunity per SKU.
- Added department-level negative, stock-out, and reorder counts.
- Preserved the existing valuation basis: VAT-exclusive last unit cost, normalized by stocking unit where applicable.
- Preserved the confirmed exclusions for inactive records and ItemClass 4.
- Preserved department-ID deduplication used to handle duplicate legacy department descriptions.

### Engineering and security

- Replaced hand-built connection strings with `SqlConnectionStringBuilder`.
- Added support for Windows integrated authentication and the `INVENTORY_DB_PASSWORD` environment variable, while preserving compatibility with the current local settings file.
- Added an in-app Database Settings panel for changing the server and database. It performs a read-only connection test, requires the exact target to pass before saving, verifies again on save, and never sends credentials to the browser UI.
- Kept credentials out of source control and supplied a safe `appsettings.example.json`.
- Made database loading asynchronous and cancellable so refreshes do not freeze the application.
- Added command/connect timeouts and cancellation propagation.
- Stopped silently hiding malformed configuration; the dashboard can now display a configuration warning.
- Replaced open-ended SQL condition arguments with a closed internal report type, reducing accidental query misuse.
- Removed an unused WebView2 WPF reference that caused a .NET 10 `WindowsBase` conflict.
- Enabled warnings-as-errors and ignored generated dependency/temp folders.

## Key findings still requiring management decisions

### 1. Currency is currently ambiguous

The old interface displayed a bare `$`, which is not sufficient for audited reporting. Confirm whether the database values are USD, TTD, or another currency and set the three-letter code in local configuration. Formal exports should always state currency in the title and metadata.

### 2. “Gross margin” is potential inventory margin, not realized profit

The dashboard calculates current retail value less current inventory cost. It does not include actual sales discounts, VAT treatment at sale, wastage, returns, or realized sales mix. Label this measure “potential gross margin on current stock” in board or accounting packs.

### 3. Reorder quantity is not yet demand-aware

The current order suggestion uses master-data minimum/reorder settings. It does not know sales velocity, supplier lead time, order frequency, pack rounding, promotions, or open purchase orders. It is appropriate as a controlled exception list, not an autonomous purchase order.

### 4. Existing Word report generation is detached from the live application

`build_dept_report.js`, `dept_report.txt`, and `Department_Valuation_Report.docx` form a manual snapshot workflow. The generator contains a server label that differs from the application’s configured target, making provenance easy to misstate. Treat the document as a historical artifact unless regenerated from the same timestamped dashboard payload. The preferred end state is one reporting pipeline that produces screen, CSV, and PDF/Word outputs from the same data contract.

### 5. Automated regression coverage is absent

The project has no test project. Calculations, query mapping, configuration loading, and CSV/export behavior should be protected before more business rules are added.

## Innovative inventory reporting roadmap

### Phase 1 — trustworthy control reporting (0–30 days)

1. **Negative-stock control workflow**
   - Assign each exception an owner and reason code: unposted receiving, sale timing, return, unit-of-measure error, count variance, or master-data issue.
   - Record opening value, adjustment, approver, and resolution timestamp.
   - KPI: negative records resolved within 48 hours; value of adjustments by reason.

2. **Ranged-product classification**
   - Add `Ranged`, `Seasonal`, `Discontinued`, `Special order`, and `Do not reorder` states.
   - Exclude non-ranged records from the operational stock-out rate while retaining them in a separate master-data quality report.

3. **Cycle-count program**
   - Count high-value and negative-stock products first.
   - Produce a daily blind count sheet and variance approval report.
   - KPI: inventory record accuracy by department and value band.

4. **Report governance**
   - Put report title, generated timestamp, server/database, filters, currency, and valuation method on every export.
   - Agree one owner for filter and valuation-rule changes.

### Phase 2 — movement and working-capital intelligence (30–90 days)

1. **Daily inventory snapshots**
   - Store an append-only daily product snapshot with quantity, unit cost, retail price, department, status, and source timestamp.
   - This unlocks trend charts, period comparisons, adjustment history, and reproducible month-end valuations.

2. **ABC/XYZ segmentation**
   - ABC: rank products by annual gross-profit contribution or sales value.
   - XYZ: classify demand stability using variation in weekly sales.
   - Use the combined class to set count frequency and service levels: AX products receive the tightest controls; CZ products receive the lightest.

3. **Days of cover and reorder risk**
   - `Days of cover = usable on-hand / average daily demand`.
   - Add supplier lead time and safety stock to calculate the projected stock-out date.
   - Report “will stock out before next delivery” rather than only “below minimum.”

   **Initial implementation:** the dashboard now incorporates the existing quantity-on-purchase-order
   field and configurable planning assumptions (`Replenishment.LeadTimeDays`,
   `SafetyStockDays`, and `TargetCoverDays`) into net available quantity, projected stock-out date,
   recommended order quantity, and an explainable action status. Supplier-confirmed delivery dates
   and actual lead-time history remain future work.

4. **GMROI and inventory turns**
   - `GMROI = annualized gross margin / average inventory cost`.
   - `Inventory turns = cost of goods sold / average inventory cost`.
   - Plot departments and SKUs on a margin-versus-turn quadrant to expose high-margin winners, traffic drivers, slow capital, and candidates for delisting.

5. **Aging and dead-stock report**
   - Use last receipt and last sale dates to classify 30/60/90/180+ day aging.
   - Show cash tied up, markdown recommendation, expiry risk, and supplier-return eligibility.

### Phase 3 — predictive and automated decisions (90–180 days)

1. **Demand forecast with explainability**
   - Forecast at weekly SKU level using seasonality, trend, promotions, and known closures.
   - Display forecast range and the variables that changed the recommendation; retain a manual override with a reason.

2. **Supplier performance scorecard**
   - Measure confirmed versus actual lead time, fill rate, late lines, price variance, return rate, and minimum-order constraints.
   - Rank purchase recommendations by both stock-out risk and supplier reliability.

3. **Scenario planner**
   - Let management adjust budget, service level, lead time, and safety stock.
   - Recalculate suggested orders, expected sales protected, and cash required without changing live data.

4. **Exception subscriptions**
   - Scheduled alerts for high-value negative stock, imminent stock-outs, unusual quantity changes, price below cost, and expiry exposure.
   - Alerts should link to a filtered report, not send unbounded spreadsheets.

5. **Inventory confidence score**
   - Combine count recency, negative quantity, movement anomalies, unit-of-measure completeness, and adjustment frequency into a transparent 0–100 confidence score per department.

## Recommended technical architecture

Keep the desktop application as the operational client, but separate the solution into clear projects as it grows:

```text
InventoryDashboard.Domain          calculations and report definitions
InventoryDashboard.Infrastructure read-only SQL repositories and snapshots
InventoryDashboard.WinForms       WebView host and application lifecycle
InventoryDashboard.Web            report UI assets
InventoryDashboard.Tests          calculation, mapping, and contract tests
```

Move SQL text into named repository methods, return immutable report records, and test every formula against known fixtures. For historical reporting, write snapshots through a separate scheduled process with least-privilege credentials; keep the interactive dashboard read-only. Add structured local logs for refresh duration, row counts, database target, and errors, explicitly excluding credentials and patient/customer data.

## Suggested test plan

| Layer | Essential tests |
|---|---|
| Configuration | Integrated security, environment password override, invalid JSON warning, invalid currency fallback |
| Calculations | stocking-unit cost normalization, zero cost, negative stock, suggested order fallback, margin percentage |
| SQL mapping | null names/costs, smallint conversions, duplicate departments, every report list |
| Report contract | JSON schema compatibility between C# and JavaScript |
| UI | navigation, active filters, table counts, CSV escaping, error/retry state, print layout |
| Database | bounded read-only integration test against a sanitized fixture database |

## Verification completed

- Release build: **passed**, 0 warnings, 0 errors.
- .NET formatting verification: **passed**.
- JavaScript syntax validation: **passed**.
- Encoding scan: **passed**; no mojibake sequences remain in project source.
- Live SQL connectivity: **passed** against `HPWIN11 / PVSQLDBN` using bounded read-only queries.
- Required product/department columns and data types: **verified**.
- No database writes, stock adjustments, purchase orders, prints, or destructive actions were performed.
- A visible end-to-end UI capture was not available from the isolated verification session; perform one operator review at the normal workstation resolution before production sign-off.

## Success measures for the next quarter

- Reduce negative-stock products from 379 to fewer than 25, with 100% assigned reasons.
- Classify 100% of the 2,290 zero-stock products as ranged, discontinued, seasonal, or special order.
- Achieve at least 98% inventory record accuracy on A-class cycle counts.
- Publish daily snapshots with no missing business days.
- Report days of cover and projected stock-out date for every ranged product.
- Track replenishment recommendation acceptance, override reason, supplier fill rate, and realized availability improvement.

---

# Production Readiness Re-Audit — 19 November 2026

**Verdict:** the reporting layer is trustworthy but the delivery/credential perimeter is not production-ready. Every number on screen can be reproduced from SQL, and nothing in the app writes to the POS database — but the documented read-only login cannot log in at all, the stored SQL password is posted into the browser page, the 10.8 MB payload is written into the install directory, and the reporting queries can block the live POS. Close the seven P1 items below before rollout.

## Gates run in this pass

| Gate | Result |
|---|---|
| `dotnet build InventoryDashboard.slnx -c Release` | **0 warnings, 0 errors** |
| `dotnet test InventoryDashboard.slnx -c Release --no-build` | **87 passed, 0 failed, 0 skipped** (988 ms) |
| `node --check wwwroot/app.js` | passed |
| `dotnet format --verify-no-changes` | **FAILED** — 20 whitespace errors (`ExpiryActionStore.cs` 8, `ExpiryActionStoreTests.cs` 3, `InventoryHealthCalculatorTests.cs` 9); the August report recorded this gate as passing |
| Live probes (read-only `SELECT`s only, no writes) | `HPWIN11` SQL Server 16.0.1210.3; `PVSQLDBN` 244,105 invoices / 455,612 detail rows / 6,257 products, last invoice 2026-11-16; `LEESQLDBN` 85,225 / 181,436 / 10,574, last invoice 2026-11-07; both databases `compatibility_level = 100`, RCSI **off** |
| Dashboard aggregates vs direct SQL (`LEESQLDBN`) | exact match: 10,550 products, 8,530 units, cost 94,719.5311, retail 134,708.0500, 30-day sales 468,013.0273, 49,359 units sold |

## Status of the 5 August 2026 findings

| Prior finding | Status |
|---|---|
| Currency was ambiguous | **Fixed** — `Reporting.CurrencyCode`, surfaced on every view and export |
| "Gross margin" was potential, not realized | **Fixed** — the KPI panel separates potential margin on retail from 30-day realized margin |
| Reorder quantity not demand-aware | **Fixed** — lead time, safety stock, target cover, open POs, pack multiples |
| Word report detached from the app | **Obsolete** — that workflow is gone from the repo |
| No automated regression coverage | **Partly fixed** — 87 unit/contract tests, but still **no test that touches SQL** |
| Formatting / build verification | **Regressed** — see the format gate above |
| (not raised) Credentials, payload delivery, DB contention | **Open** — the P1 items below |

## Findings

### P1-1 · The documented read-only login cannot log in, and read-only is not enforced by the server

`inv_dashboard_ro` (the account in `appsettings.example.json` and the README) is `is_expiration_checked = 1`, `LOGINPROPERTY('IsExpired') = 1`, `DaysUntilExpiration = 0`, and it has **no database user and no grants** in either `PVSQLDBN` or `LEESQLDBN` (`sys.database_principals` has no row; 0 permissions). So the SQL-auth path cannot work even with a fresh password. The only working configuration is Windows integrated security, and `IS_SRVROLEMEMBER('sysadmin') = 1` for the account the app ran under — the "read-only dashboard" currently has full write rights at the database level.

*Fix:* create a dedicated login with a managed/rotating password, map a user in each target database, grant `db_datareader` + `VIEW DEFINITION` only, and extend the settings "Test connection" to report the effective grants and warn when the login is `sysadmin`/`db_owner` or cannot `SELECT` one probe table.
*Acceptance:* a `SELECT` as the app login succeeds, `UPDATE dbo.tblProducts` fails with permission denied, and the settings screen reports "read-only access verified".

### P1-2 · The stored SQL password is posted into the WebView page

`MainForm.cs:120` returns `Password = _config.Connection.Password` on `get-settings`, and `wwwroot/app.js:87` writes it into `#passwordInput`. `MainForm.cs:70-71` disables context menus and the status bar but leaves `AreDevToolsEnabled` at its `true` default, so the plaintext credential is one F12 away. This contradicts `PROFESSIONALIZATION_REPORT.md:49` ("never sends credentials to the browser UI") and the field's own placeholder ("Blank keeps the stored password") — the browser never needs the value, because `AppConfig.SaveConnection` (`AppConfig.cs:176-177`) and `InventoryService.TestConnectionAsync` (`InventoryService.cs:253-257`) already preserve a blank password.

*Fix:* drop `Password` from `ConnectionSettingsData`, remove the assignment in `app.js`, and set `AreDevToolsEnabled = false` and `AreBrowserAcceleratorKeysEnabled = false`.
*Acceptance:* a grep for `Password` in the `get-settings` branch returns nothing; the settings dialog opens with an empty password field; the stored password still survives a save with the field untouched.

### P1-3 · The dashboard payload is written into the install directory

`MainForm.cs:357-360` writes `wwwroot\data.json` next to the executable — 10.8 MB against `LEESQLDBN` on every refresh. Under a `Program Files` or all-users install that write raises `UnauthorizedAccessException` and the dashboard can never display data; two instances overwrite each other; and live cost/price data is left sitting in the shipped asset folder. (`dist\InventoryDashboard\wwwroot\data.json` is still there from a previous run.)

*Fix:* write the payload to `%LOCALAPPDATA%\InventoryDashboard\payload\data.json` and serve it through a second `SetVirtualHostNameToFolderMapping` (for example `payload.local`) or a `WebResourceRequested` handler; keep the existing atomic temp+move.
*Acceptance:* refresh succeeds with the executable in a read-only folder; two instances refresh independently; no `data.json` exists anywhere in the install tree.

### P1-4 · Reporting queries can block the live POS database

Both targets run `READ_COMMITTED_SNAPSHOT = OFF` at `compatibility_level = 100`, so the shared locks taken by the multi-CTE 30-day sales scans (455,612 detail rows on `PVSQLDBN`) are held for the duration of each refresh — measured 2.1–2.6 s against `LEESQLDBN`, longer on the busier store. A refresh during trading hours can hold up POS sales inserts.

*Fix:* issue `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED` on the reporting connection (or `WITH (NOLOCK)` on the detail/invoice joins), or point the app at a replica/secondary with `ApplicationIntent=ReadOnly`. Keep the isolation statement inside `CreateCommand`'s connection so no path can forget it.
*Acceptance:* the command text carries the isolation level; a blocking-chain probe during a refresh shows no lock waits against `tblInvoices`/`tblInvoiceDetails` inserters.

### P1-5 · Nothing detects a stale or implausible target

`LEESQLDBN`'s last invoice is 2026-11-07 (12 days before this audit) and 10,152 of 10,550 included products (96%) report zero on-hand with zero negatives — implausible for a trading store (`PVSQLDBN`: 594 negative, 2,775 zero). The UI still shows a green "Live data" pill, and because every window is anchored to `MAX(InvoiceDate)` the "30-day sales" figures look current no matter how old the data is.

*Fix:* carry `DataAsOf` (the `MAX(InvoiceDate)` already computed in SQL) in the payload, show it in the header, and warn when it is older than a configurable threshold; make the settings test reject targets that fail product-count/last-invoice thresholds unless the operator overrides.
*Acceptance:* pointing at `LEESQLDBN` shows a named staleness warning; `PVSQLDBN` does not.

### P1-6 · Configuration is copied into build output and has drifted into four disagreeing copies

`InventoryDashboard.csproj` copies `appsettings.json` to the output directory, so a publish from a workstation that holds a live password ships it. The copies on disk right now disagree: repository root `HPWIN11/PVSQLDBN` (SQL auth), `bin\Release` `hpwin11/LEESQLDBN` (integrated), `dist\InventoryDashboard` `localhost/SKYSQLDBNT` (integrated), `dist\InventoryDashboard-selfcontained` `HPWIN11/DBYSQLDB` (integrated). Operators cannot tell which target a packaged app will hit.

*Fix:* stop copying the user configuration; load it from one documented location (`%LOCALAPPDATA%\InventoryDashboard\appsettings.json`, seeded from the example on first run), and add an About/diagnostics panel showing version, resolved config path, target, and log folder.
*Acceptance:* a publish folder contains only `appsettings.example.json`; the About panel names the config path actually in use; no credential appears in any published file.

### P1-7 · No CI, and the formatting gate has regressed

There is no `.github/workflows` (or any other pipeline): build, tests, and format verification only run when a person remembers. `dotnet format --verify-no-changes` currently fails with 20 whitespace errors across three files.

*Fix:* add a workflow that builds Release, runs the test suite, runs `node --check` and `dotnet format --verify-no-changes` on push and pull request; clear the 20 whitespace errors.
*Acceptance:* green CI on `main`; the format gate returns exit code 0 locally.

### P2 items

1. **No single-instance guard.** Every local store serializes with an in-process `SemaphoreSlim` only (`InventorySnapshotStore.cs`, `PurchaseOrderStore.cs`, `InventoryGovernanceStore.cs`, `ExpiryActionStore.cs`); two instances interleave writes to the same `%LOCALAPPDATA%` JSON files. Add a named mutex at startup or OS file locks.
2. **Missing WebView2 runtime crashes instead of guiding.** `MainForm.cs:63` awaits `EnsureCoreWebView2Async` inside `async void OnLoad` with no handler; on a machine without the runtime this is an unhandled exception. Preflight `CoreWebView2Environment.GetAvailableBrowserVersionString()` and show an actionable message.
3. **No content security policy.** `wwwroot/index.html` has no `Content-Security-Policy`; add `default-src 'self'` (the page loads one local script and one local stylesheet, so this is cheap).
4. **Swallowed IPC errors.** `MainForm.cs:178-181` catches malformed web messages with an empty `catch`; log at Warning with the command name.
5. **PO line authority.** `PurchaseOrderStore.SaveAsync` recomputes `LineCost` and both totals (`:92-96`) but trusts the client's `UnitCost` and does not enforce pack-multiple quantities. Resolve unit cost from the payload server-side and round/validate quantity against `PackSize`.
6. **No installer, signature, or upgrade path.** Distribution is a folder plus a shortcut; SmartScreen will warn on first run and there is no versioned upgrade that preserves `%LOCALAPPDATA%` workpapers. Ship a signed MSIX/Inno package and an About panel with the version.
7. **No database-touching test.** All 87 tests are unit/contract tests; schema compatibility at `compatibility_level = 100` is proven only by manual probes. Add an opt-in read-only integration test gated by an environment variable.
8. **Local workpapers are workstation-scoped.** PO drafts, expiry actions, governance annotations, and snapshots live in per-user JSON with no backup, sync, or audit trail. State this in the README; if two machines will use the app, move them to a shared store.
9. **Second application in the working tree.** `Pharmacy/` (its own project, own branding) is untracked and was being compiled into this project until the exclusion was added today. Commit it as its own solution or delete it.

## What is already solid — do not disturb

- **Every SQL statement is a constant.** No user input is ever concatenated into a query; `LiveFilter()` emits only fixed predicates chosen from configuration (`InventoryService.cs:41-47, 295-336`). No SQL-injection surface exists.
- **One source of truth for valuation.** `InventorySql.cs` holds the cost, retail, unit-cost, unit-retail, and suggested-quantity fragments used verbatim by every report.
- **The numbers reconcile.** Today's dashboard figures matched a direct `sqlcmd` run of the same SQL to the decimal (table above).
- **Local writes are careful.** Atomic temp-file + `File.Move(..., true)`, per-store semaphores, corrupt-JSON recovery that returns an empty list instead of crashing, and a 365-day snapshot trim (`InventorySnapshotStore.cs:86-108`).
- **PO workpaper validation.** Vendor and line validation, recomputed totals, and an explicit status-transition map (`PurchaseOrderStore.cs:52-57, 119-120, 155-164`).
- **The C#↔JavaScript contract is pinned by tests** (`DashboardContractTests.cs`), so a DTO rename fails the suite before it breaks the UI.
- **Credential hygiene in logs and source control.** `appsettings.json` is git-ignored, the example ships a blank password, logs carry target/row counts/errors and no credentials, and 14-day retention is configured.
- **WebView hardening that is already right:** `DenyCors` virtual host, default context menus and status bar off, typed single-command IPC switch, and `TryGetWebMessageAsString` for the string-payload contract.

## Explicit do-not rules

- Do **not** add any write path from this app to the POS database. Negative stock is a data-quality problem to be reconciled in the POS, not adjusted here.
- Do **not** "solve" the settings problem by sending credentials to JavaScript or by adding `Access-Control-Allow-Origin: *`.
- Do **not** raise the SQL dialect floor. Both target databases are `compatibility_level = 100` — no `STRING_AGG`, `TRIM`, `OFFSET`, `TRY_CAST`, `CONCAT_WS`, or `DROP IF EXISTS`.
- Do **not** apply schema changes, indexes, or migrations from this application.
- Do **not** commit `appsettings.json`, `dist/`, `bin/`, `obj/`, or the generated `data.json`.

## Release gate

Ship when all of the following are true, with evidence attached:

- [ ] P1-1 least-privilege login exists, is verified by a failing `UPDATE`, and the settings test reports it
- [ ] P1-2 no credential crosses the WebView boundary; DevTools disabled
- [ ] P1-3 payload written outside the install tree; refresh works from a read-only folder
- [ ] P1-4 reporting connection uses `READ UNCOMMITTED` (or a read replica)
- [ ] P1-5 `DataAsOf` shown and staleness/improbability warns
- [ ] P1-6 single documented config location; nothing credentialed in publish output; About panel shows version/target/log path
- [ ] P1-7 CI green (build + 87 tests + format + JS syntax)
- [ ] Operator acceptance: one full refresh, one PO draft, one print on the target workstation

**Not verified in this pass:** refresh timing against `PVSQLDBN` (only `LEESQLDBN` was timed), first-run behaviour on a machine without the WebView2 runtime, printed output on a physical printer, and two-instance concurrency. These need an operator session, not another audit.

---

# Resolution — version 1.2.0 (19 November 2026)

Implemented in the same working tree, verified by build, tests, a live refresh, and UI capture. The audit findings above are left intact; this table records what changed and how it was proven.

| Finding | Status | Evidence |
|---|---|---|
| P1-1 read-only login cannot log in / privileges unenforced | **Open — operator action** | `inv_dashboard_ro` still expired with no database user. README now states the required grants (`db_datareader` + `VIEW DEFINITION`) and warns that integrated security inherits the Windows account's rights. Creating/rotating the login is a DBA step, not an app change. |
| P1-2 stored password posted into the WebView | **Fixed** | `ConnectionSettingsData` no longer has a `Password` property (`Models.cs`), `get-settings` does not send one (`MainForm.cs`), `app.js` leaves the field blank, `AreDevToolsEnabled`/`AreBrowserAcceleratorKeysEnabled`/autofill disabled. Guarded by `ConnectionSettings_NeverSerializesAStoredPassword`. |
| P1-3 payload written into the install directory | **Fixed** | Payload is written to `%LOCALAPPDATA%\InventoryDashboard\payload\data.json` (10,799,727 bytes after a live refresh) and served on the `payload.local` reserved host; `bin\Release\...\wwwroot` now contains only `app.js`, `index.html`, `styles.css`. A second instance can no longer clobber the shipped assets, and `wwwroot\data.json` is git-ignored and excluded from the content glob. |
| P1-4 reporting queries can block the POS | **Fixed** | `SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED` is issued on the reporting connection immediately after open (`InventoryService.cs`); the refresh log line now records `Isolation=ReadUncommitted` and it appears in every refresh since (1.7–2.4 s against `LEESQLDBN`/`SKYSQLDBNT`). |
| P1-5 no freshness/implausibility guard | **Fixed** | `KpiData.DataAsOf` / `DashboardPayload.DataAsOf` carry `MAX(InvoiceDate)`; `Domain/DataFreshness.cs` produces the warning; `Reporting.StaleDataWarningDays` (default 3) sets the threshold. Verified live: pointing at `LEESQLDBN` rendered "Sales data ends 2026-11-07, 12 days ago…" and the header shows `sales data to Nov 7, 2026`. 7 new tests. |
| P1-6 configuration copied into output and drifted | **Fixed** | Configuration resolves to `%LOCALAPPDATA%\InventoryDashboard\appsettings.json` with one-time adoption of a legacy file beside the exe; the project ships only `appsettings.example.json`. The settings dialog shows version, target, config path, log folder, and data cache. Verified: the published output carries no credential, and a save from the UI wrote to the per-user path. |
| P1-7 no CI / format gate regressed | **Fixed** | `.github/workflows/ci.yml` runs restore, Release build, tests, `dotnet format whitespace --verify-no-changes`, `node --check`, and a "no committed appsettings.json" guard. The 20 whitespace errors are fixed and the gate now exits 0. |
| P2-1 no single-instance guard | **Fixed** | Named mutex in `Program.cs`; a second launch shows a message and exits. |
| P2-2 missing WebView2 runtime crashes | **Fixed** | `CoreWebView2Environment.GetAvailableBrowserVersionString()` preflight with an actionable message and link; initialisation is wrapped in a handler. |
| P2-3 no content security policy | **Fixed** | `default-src 'self'` policy in `index.html` (inline styles allowed for the existing table widths; `connect-src` permits the payload host). |
| P2-4 swallowed IPC errors | **Fixed** | Malformed messages now log a warning instead of disappearing. |
| P2-5 PO line authority | **Fixed** | `Domain/PurchaseOrderCostValidator.cs` re-reads every ordered product's per-unit cost from the database before a draft is saved (`InventoryService.VerifyPurchaseOrderCostsAsync`) and rejects an order whose costs moved or whose product disappeared; a database that cannot be reached is logged and skipped so a local workpaper still saves. 6 new tests. |
| P2-6 installer/signature/upgrade path | **Partly fixed** | `tools/build-distribution.ps1` produces reproducible packages, a release manifest with per-exe hashes, and archive checksums; the payload/config/WebView2 profile all live in `%LOCALAPPDATA%`, so an upgrade is a folder swap. Still unsigned (SmartScreen warns) and no MSI/MSIX — that needs a code-signing certificate and an owner decision. |
| P2-7 no database-touching test | **Open** | Suite is now 98 unit/contract tests; schema compatibility is still proven only by manual probes. |
| P2-8 workstation-scoped workpapers | **Documented** | README lists every file the app writes and where. Sharing between machines remains out of scope. |
| P2-9 `Pharmacy/` second app in the tree | **Open** | Left untracked and excluded from this build; deciding commit-vs-delete is the owner's call. |

## Gate results after the changes

| Gate | Result |
|---|---|
| `dotnet build InventoryDashboard.slnx -c Release` | 0 warnings, 0 errors |
| `dotnet test InventoryDashboard.slnx -c Release --no-build` | **104 passed, 0 failed** |
| `dotnet format --verify-no-changes` | exit code 0 |
| `node --check wwwroot/app.js` | passed |
| Live refresh (`hpwin11/LEESQLDBN`, then `SKYSQLDBNT`) | payload served from `%LOCALAPPDATA%`, isolation logged, staleness banner rendered on the stale target, dashboard figures unchanged (10,550 products / 94,719.5311 cost / 468,013.0273 sales) |
| Packaged build, unzipped to a clean folder | launched, refreshed in 2.5 s, rendered the full dashboard; nothing written into the install folder; WebView2 profile created under `%LOCALAPPDATA%\InventoryDashboard\webview2` |

**Still required before rollout:** create the least-privilege login (P1-1), then an operator acceptance pass — one refresh, one PO draft, one print — on the target workstation. Code signing and a database-touching test remain open by design.

## Distribution build — 1.2.0 (19 November 2026)

`tools\build-distribution.ps1` is the single entry point: it publishes both runtimes, strips symbols, copies the README, refuses to package a credential or generated payload, zips each package, and writes the manifest and checksums.

| Artifact | Size | Notes |
|---|---|---|
| `dist\InventoryDashboard-1.2.0-win-x64\` / `.zip` | 9.4 MB (60 files) / 3.2 MB | Framework-dependent (needs .NET 10 Desktop Runtime) |
| `dist\InventoryDashboard-1.2.0-win-x64-selfcontained\` / `.zip` | 111.2 MB (exe + `wwwroot`, 4 entries) / 44.5 MB | Self-contained single file, no .NET install required |
| `dist\release-1.2.0.json` | — | Version, commit `d084fb6`, build time, SDK 10.0.303, per-package exe version/size/SHA-256, prerequisites |
| `dist\SHA256SUMS.txt` | — | Archive checksums (verified against the files) |

Package hygiene verified after the build: no `appsettings.json`, no `data.json`, no `*.WebView2` profile folder, no `.pdb` or assembly `.xml` files in either package. No `.lnk` is shipped — a Windows shortcut stores an absolute target and breaks as soon as the package is unzipped elsewhere; the README carries the one-line PowerShell to create one instead.

Executable version reported by Windows and by Settings → Diagnostics: `1.2.0.0`. Satellite resource folders (de/es/fr/it/ja/ko) are excluded via `SatelliteResourceLanguages`, which cut the framework-dependent package from 12.6 MB to 9.4 MB.



