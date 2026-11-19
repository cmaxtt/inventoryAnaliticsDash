# WECSQLDBM — Gap Analysis for the Inventory Analytics Dashboard

**Prepared:** 2026-08-21 · **Target DB:** `WECSQLDBM` on `HPWIN11` (SQL Server 2022, SSPI)
**Reference (working) DB:** `PVSQLDBN` on `HPWIN11`
**App:** Park View Drugs Inventory Analytics Dashboard (WinForms + WebView2)

---

## 1. Executive summary

The app does **not** fail against `WECSQLDBM` because of missing tables or missing fields —
every table and every column the app queries **exists and is type-compatible**. The app actually
runs and computes inventory valuation correctly (11,537 live products, $558,485 cost / $1,172,137 retail).

The real reason the reports "don't work" is a **data-location mismatch**:

1. **Sales** are recorded in `tblPresInvoices` / `tblPresInvoiceDetails` (51,069 / 89,127 rows,
   $3.0M, 2023→2026), but the app reads `tblInvoices` / `tblInvoiceDetails` — which are **empty (0 rows)** in this store.
2. **Purchase orders** are absent — `tblPurchaseOrders` is **empty (0 rows)**, so the Supplier
   PO register and receipt→PO linkage return nothing.

So the "missing" items are **not schema objects** — they are the **query source tables' data**,
plus a small set of **query changes** to point the sales engine at the correct tables.

---

## 2. Schema verdict: nothing is missing

### 2.1 All 9 app-required tables are present

| # | Table (as the app queries) | In WECSQLDBM? |
|---|---|---|
| 1 | `tblProducts` | ✅ present (11,640 rows) |
| 2 | `tblInvoices` | ✅ present (**0 rows**) |
| 3 | `tblInvoiceDetails` | ✅ present (**0 rows**) |
| 4 | `tblDepartments` | ✅ present (21 rows) |
| 5 | `tblVendors` | ✅ present (109 rows) |
| 6 | `tblBarcode` | ✅ present (13,667 rows) |
| 7 | `tblPurchaseOrders` | ✅ present (**0 rows**) |
| 8 | `tblReceivedPurchase` | ✅ present (3,457 rows) |
| 9 | `tblExpiryProducts` | ✅ present (38,152 rows) |

### 2.2 All app-required fields are present and type-compatible

Every column referenced by the app's SQL (`InventoryService.cs` / `InventorySql.cs`) was verified
against the live `WECSQLDBM` schema. **Zero missing columns, zero renamed columns, zero type
mismatches.** Notable points:

- `tblProducts` has all valuation/reorder columns: `ProductCode`, `ProductName`, `ItemClass`,
  `Inactive`, `SalesPrice1`, `UnitRetSP`, `LastUnitCost`, `StockingUM`, `QuantityOnHand`,
  `MinimumStock`, `ReorderQuantity`, `PurchaseByQty`, `QuantityonPurchaseOrders`, `VendorID`,
  `DepartmentID`, `ProductID`.
- `tblVendors` has the oddly-cased `VendoRName`, plus `Contact`, `Telephone1`, `VendorEmail`.
- `tblBarcode` has `ProductCode`, `Barcode`, `Deleted`.
- `tblDepartments` has `DepartmentID`, `DepartmentName`.
- `tblReceivedPurchase` has `ID`, `PDate`, `VendorID`, `VendorName`, `InvoiceNo`, `NoItems`, `PurchCost`, `PoNo`.
- `tblExpiryProducts` has `ID`, `ProductCode`, `VendorID`, `ExpiryDate`, `Expired`, `Disabled`.
- `tblInvoices` / `tblInvoiceDetails` have `InvoiceID`, `InvoiceDate` / `ProductCode`, `Quantity`, `PricePerUnit`, `CostPerUnit`.

WECSQLDBM also carries a few *extra* columns (`FifoCost`, `FifoCostPerUnit`, `RefCode`,
`Average_Monthly_Sale`, `BfStk`) and slightly different column ordering — all harmless because the
app queries **by name**.

---

## 3. Side-by-side: what the app reads vs. what each DB holds

| Table | PVSQLDBN (works) | WECSQLDBM (doesn't) | Impact |
|---|---|---|---|
| `tblInvoices` | **228,905** | **0** | ❌ all sales/velocity/revenue = 0 |
| `tblInvoiceDetails` | **428,451** | **0** | ❌ no line-level demand data |
| `tblPresInvoices` | 17,431 | **51,069** | 💡 the *actual* sales table in WEC |
| `tblPresInvoiceDetails` | 39,634 | **89,127** | 💡 the *actual* line table in WEC |
| `tblPurchaseOrders` | 2 | **0** | ❌ empty Supplier PO register |
| `tblReceivedPurchase` | 1,821 | 3,457 | receipts exist, but cannot link |
| `tblProducts` | 5,790 | 11,640 | ✅ inventory valuation works |

> Both databases *have* the `tblPres*` tables. Park View (PVSQLDBN) does most business in
> `tblInvoices` (retail); WEC (WECSQLDBM) records its sales in `tblPresInvoices`. The app only
> ever reads `tblInvoices`, which is why it works for one store and not the other.

---

## 4. Query-by-query behaviour against WECSQLDBM

Verified by executing the app's actual SQL (not just schema inspection):

| App view | Query result against WECSQLDBM | Root cause |
|---|---|---|
| KPI inventory (cost/retail) | ✅ works — 11,537 products, 452,000 units, $558,485 / $1,172,137 | products table populated |
| KPI sales (30-day) | ❌ **0 units / $0 revenue / $0 margin** | `tblInvoices` empty |
| Sales & velocity | ❌ all zero; every product = "no demand" | `tblInvoices` empty |
| Department performance | ⚠️ valuation OK, sales columns zero | `Sales30` CTE empty |
| ABC classification | ⚠️ everything classified "C" | no revenue to rank on |
| Replenishment plan | ⚠️ only min-stock/reorder fallback (no demand-aware qty) | no velocity |
| Dead stock | ⚠️ inflated — *everything* with QOH>0 and no sales counts as dead | no sales history |
| Supplier PO register | ❌ empty | `tblPurchaseOrders` = 0 |
| Receipt coverage / linkage | ❌ 3,457 receipts, **0 linked, 3,457 unlinked** | no POs to match |
| Expiry risk | ⚠️ works, but sell-through = "NO_RECENT_DEMAND" everywhere | no sales to estimate |
| Expiry data quality | ✅ works | table populated |

---

## 5. Data-quality warning (WEC-specific)

`tblPresInvoiceDetails.CostPerUnit` produces a **−$26,786,746 margin** against $2,992,228 revenue
(average cost $12.72 vs average price $11.52, with outliers up to $3,945). Before trusting gross
profit / margin / realized-margin figures after repointing the queries, confirm what `CostPerUnit`
means in this store (it may be a wholesale/batch cost, or contain entry errors). The same column in
PVSQLDBN's retail table also averages cost > price, so this is a broader master-data question.

---

## 6. What is "missing" — the actionable list

### Tables — none missing
No table needs to be created. All 9 required tables exist with the correct names.

### Fields — none missing
No column needs to be added. Every column the app reads is present and type-compatible.

### Queries — 1 change needed (sales source)

The app's sales CTEs hard-code `tblInvoices` / `tblInvoiceDetails`. To work against WECSQLDBM
(and stay correct for PVSQLDBN), repoint the sales source to the prescription tables — which have
**identical field names** (`InvoiceID`, `InvoiceDate`, `ProductCode`, `Quantity`, `PricePerUnit`,
`CostPerUnit`):

| Location in `InventoryService.cs` | Current source | Change to |
|---|---|---|
| `LoadKpiAsync` — `MaxD` + `Sales30` CTEs | `tblInvoices` / `tblInvoiceDetails` | `tblPresInvoices` / `tblPresInvoiceDetails` |
| `LoadDepartmentsAsync` — `MaxD` + `Sales30` CTEs | same | same |
| `LoadAllProductsWithVelocityAsync` — `MaxD` + `Sales30` + `Sales90` CTEs | same | same |
| `LoadExpiryRisksAsync` — `MaxD` + `Sales30` CTEs | same | same |

Three implementation strategies (recommended first):

- **A. UNION both sources (recommended, store-agnostic).** Make `Sales30`/`Sales90`/`MaxD` union
  `tblInvoices`+`tblInvoiceDetails` with `tblPresInvoices`+`tblPresInvoiceDetails`. Works for both
  stores without config and without missing either channel.
- **B. Point at the prescription tables** (`tblPresInvoices`/`tblPresInvoiceDetails`) — simplest
  one-line change, but would drop retail sales if a store uses `tblInvoices`.
- **C. Config-driven table mapping** — add a `SalesSource` setting (e.g. `"Invoice"` | `"PresInvoice"` | `"Both"`)
  so each store selects its own source without code changes.

### Data — the underlying gap (not fixable in code alone)

- **$3,005,226 of sales history** (51,069 invoices, 2023-09-30 → 2026-08-19) sits in `tblPresInvoices`
  and is currently invisible to the app.
- **Purchase-order history** is absent (`tblPurchaseOrders` = 0). If WEC records purchasing in
  `tblPurchases`/`tblPurchaseDetails` (3,307 / 32,462 rows) instead of a PO register, a similar
  repoint is needed for the Supplier PO view — or that view should be accepted as empty.

---

## 7. Bottom line

| Question | Answer |
|---|---|
| Missing tables? | **None** — all 9 exist. |
| Missing fields? | **None** — all ~40 referenced columns exist, correct types. |
| Missing queries? | **One change**: repoint the sales CTEs from `tblInvoices`/`tblInvoiceDetails` to `tblPresInvoices`/`tblPresInvoiceDetails` (or union both). |
| Missing data? | **Yes** — the store's $3.0M sales history is in `tblPres*`, and `tblPurchaseOrders` is empty. |

The app is already **schema-compatible** with WECSQLDBM. Making it "work" is a small query change
plus a decision on how to handle the empty PO register and the `CostPerUnit` margin semantics.
