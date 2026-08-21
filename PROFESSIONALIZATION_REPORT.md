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
