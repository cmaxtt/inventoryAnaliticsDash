# Codex Upgrade Notes

## Purpose of this document

This file is a handoff and context record for the recent InventoryDashboard refactor. It documents what was added or changed, why it was added, how the current behavior is intended to work, and which database assumptions still need confirmation.

The primary reason for keeping this document in the repository is to give future implementation work a reliable starting point. The application connects to a legacy SQL Server/POS database whose names and fields do not always explain their business meaning. Where the code has verified a fact from the live schema, it is identified as verified. Where the application currently makes a planning assumption, it is identified as an assumption and should be corrected when the business rules are supplied.

Please add clarifications to the **Business context to confirm** section rather than silently changing the meaning of a field in future work.

## Project and architecture at the time of this handoff

- Application: `InventoryDashboard`, a .NET Windows desktop application with an embedded local web UI.
- UI files: `wwwroot/index.html`, `wwwroot/app.js`, and `wwwroot/styles.css`.
- Application/service layer: `InventoryService.cs`, `MainForm.cs`, `Program.cs`, and the domain/model files in the project root.
- Test project: `InventoryDashboard.Tests`.
- Database: legacy SQL Server/POS data source, queried through the application’s configured connection.
- Legacy-system constraint: the POS database is treated as a source of truth and is read only by these new dashboard features. The new local workflows do not write purchase orders, receiving records, inventory quantities, supplier records, or expiry rows back to POS.
- Local workpapers are stored under the current user’s local application-data folder, not in the POS database.

The project also has legacy VB6/Crystal SQL concerns elsewhere in the broader workspace. Existing legacy source is to be preserved. Automated verification must not physically print reports or make destructive live-database changes.

## Summary of recent changes

### 1. Project cleanup and baseline documentation

Unnecessary/generated project artifacts were removed where they were inside the application’s scope, and generated local state such as `.hermes/` was added to the ignore rules. The README’s test count was corrected as the automated suite grew.

The adjacent `CMAXREG1_NET10` project was treated as out of scope and was not removed or reset.

**Reason:** keep the repository focused on the dashboard, avoid committing machine-generated state, and preserve unrelated user work.

### 2. Replenishment-risk calculations

The dashboard now calculates planning-oriented replenishment indicators. The relevant configuration defaults are:

- lead time: 7 days;
- safety stock: 7 units/days as represented by the current calculation;
- target cover: 30 days.

`ProductRow` now includes values such as:

- `NetAvailableQty`;
- `DaysOfCoverIncludingOnOrder`;
- `ProjectedStockoutDate`;
- `RecommendedOrderQty`;
- `RecommendedOrderCost`;
- `ReplenishmentAction`.

`InventoryHealthCalculator.ApplyReplenishmentRisk` uses on-hand stock plus open purchase-order quantity when calculating projected coverage. Reorder candidates exclude products classified as `DISCONTINUED` or `DO_NOT_REORDER`.

**Reason:** a raw stock count is not enough for an inventory-management user. The user needs to see which items are likely to run short and a suggested quantity for planning.

**Important boundary:** these are planning recommendations, not supplier commitments, demand forecasts, or an assertion that the POS reorder fields have exactly the same semantics. The defaults must eventually be replaced or made configurable according to the business’s actual lead-time, safety-stock, pack-size, and service-level rules.

### 3. Local inventory snapshots and trend cards

Added:

- `InventorySnapshotStore.cs`;
- `IInventorySnapshotStore`;
- `LocalInventorySnapshotStore`;
- `InventorySnapshot` and `InventoryTrendData` models;
- `DashboardPayload.Trends`;
- overview trend cards in the web UI.

Snapshots are stored at:

`%LOCALAPPDATA%\InventoryDashboard\snapshots.json`

The snapshot is local and contains dashboard-level trend information. It does not intentionally store database credentials or product-level source data.

**Reason:** inventory health is more useful when the user can compare today’s position with previous dashboard runs instead of viewing only a single point in time.

### 4. Governance and exception annotations

Added:

- `InventoryGovernanceStore.cs`;
- `IInventoryGovernanceStore`;
- `LocalInventoryGovernanceStore`;
- governance fields on `ProductRow`;
- `GovernanceAnnotation` and `GovernanceAnnotationInput`;
- exception-management UI and `save-governance` handling in `MainForm`.

The stored fields include:

- operational classification;
- exception owner;
- exception reason;
- due date;
- notes;
- target server/database metadata;
- update timestamp.

Governance data is stored at:

`%LOCALAPPDATA%\InventoryDashboard\governance.json`

The exception view allows a user to classify, assign, explain, date, and annotate an exception. Local classification can remove `DISCONTINUED` and `DO_NOT_REORDER` items from the reorder queue.

**Reason:** recommendations without ownership and follow-up information become another unattended report. The annotations provide a lightweight operational workflow without changing POS master data.

**Important boundary:** classifications are local dashboard decisions until a POS master-data workflow is explicitly designed and approved.

### 5. Database settings form and connection handling

The database settings form was refactored into clearer sections:

1. Connection target;
2. Authentication;
3. Verify and save.

The form validates the target, shows a connection-target preview, reports test results, and provides success messaging after saving.

The key bug fixed was the blank-password behavior. When the password field is blank, the connectivity test reuses the stored password or the `INVENTORY_DB_PASSWORD` environment value. `AppConfig.SaveConnection` also preserves the existing password when the replacement password is blank.

**Reason:** users need to change server and database independently, verify connectivity before committing the change, and avoid accidentally erasing a working password simply because the password box was left blank.

**Security note:** passwords are not documented here. The future implementation should continue to avoid placing credentials in UI logs, snapshots, governance files, purchase-order files, or this document.

### 6. Local supplier purchase-order foundation

Added:

- `PurchaseOrderStore.cs`;
- `IPurchaseOrderStore`;
- `LocalPurchaseOrderStore`;
- `PurchaseOrderLine`;
- `PurchaseOrderDraftInput`;
- `PurchaseOrderDraft`;
- `PurchaseOrderStatusInput`;
- local purchase-order persistence registration in `Program.cs`;
- service methods for saving drafts and changing local PO status;
- `DashboardPayload.PurchaseOrders`;
- `save-po-draft`, `approve-po`, and `update-po-status` handlers in `MainForm`.

Local purchase orders are stored at:

`%LOCALAPPDATA%\InventoryDashboard\purchase-orders.json`

The current local lifecycle is:

```text
DRAFT -> APPROVED -> SUBMITTED -> PARTIALLY_RECEIVED -> RECEIVED
   |         |           |                 |
   +---------+-----------+-----------------+--> CANCELLED
```

The actual allowed transitions are guarded in the store. Terminal states are `RECEIVED` and `CANCELLED`.

The PO builder supports saving a draft, approving a draft, exporting, and printing a local workpaper. Local status changes do not update POS receiving or on-hand quantities.

**Reason:** the dashboard needs a controlled planning workpaper before an integration with the POS purchasing process is attempted.

**Important boundary:** “approved” and “submitted” currently mean local workflow states. They do not mean that a POS PO was created, emailed to a supplier, or accepted by a supplier.

### 7. Select items and quantities for the PO generator

The Supplier purchase order (PO) generator now lets the user choose exactly which proposed items belong in the local PO and adjust quantities.

The table includes:

- an Include checkbox;
- product code and description;
- supplier and department context;
- on-hand/open-order information;
- suggested order quantity and cost;
- editable order quantity;
- line cost and retail context.

The selection behavior is:

- candidates are initially selected by default;
- selecting or clearing a row is stored in an in-memory map keyed by product code;
- clearing a row disables its quantity input and displays a dash for its calculated line amounts;
- only selected rows with a positive quantity are saved, approved, exported, or printed;
- the PO summary totals selected units, selected cost, and selected retail value only;
- selection is preserved while changing the supplier, department, and search filters during the current page session;
- changing the underlying dashboard payload resets the selection map because the candidate set has changed.

The controls include:

- **View:** All items, Selected items, or Unselected items;
- **Select all visible / Unselect all visible:** changes the selection state of the currently visible rows;
- **Selected first / Default order:** toggles sorting so selected rows can be reviewed together or the normal recommendation order can be restored.

The select-all control applies to the current visible result after the active supplier, department, search, and selection-view filters. Saving/exporting uses all selected candidates, not only the currently visible subset. This prevents a user from accidentally losing selected lines merely because a filter is active.

**Reason:** a recommended reorder list is not automatically a final supplier order. The user must be able to remove unsuitable items, control quantities, review selected lines as a group, and produce a PO containing only deliberate selections.

### 8. Supplier scorecard based on local PO lifecycle

The Supplier PO view now includes a local supplier scorecard. It summarizes, by vendor:

- local PO count;
- open local POs;
- submitted local POs;
- received local POs;
- open value;
- recorded spend in the local PO workpapers.

It is labeled **Local PO lifecycle** and **manual status only**.

**Reason:** supplier workload and open purchasing commitments should be visible in one place.

**Limitation:** this is not yet a delivery-performance scorecard. Without reliable receipt-to-PO linkage, it does not claim to calculate delivery time, fill rate, late lines, price variance, or returns.

### 9. Read-only POS purchase-order and receiving visibility

The dashboard now reads the POS purchase-order register and displays it separately from local workpapers. The POS panel includes:

- legacy PO/reference number;
- supplier;
- order date;
- required-by date when populated;
- ordered value;
- receipt count found by the current linkage rule;
- latest receipt date;
- linkage status.

The application also displays receipt coverage and a reconciliation queue for unmatched receipt headers.

**Reason:** users need to distinguish local planning work from purchase orders that actually exist in POS, and they need visibility into whether receiving records can be reconciled.

**Explicit undo:** a previous POS PO register update that added a line-count column was undone at the user’s request. The POS register should not be documented or treated as containing that column in the current implementation.

### 10. POS receipt linkage analysis and reconciliation queue

The current read-only linkage rule joins POS purchase orders to receipt headers by purchase-order number (`tblPurchaseOrders.PoNo = tblReceivedPurchase.PoNo`) and only treats positive PO numbers as known PO links.

The live database inspection found:

- total receipt headers: 1,821;
- receipt headers linked by the current rule: 0;
- unlinked receipt headers: 1,821;
- aggregate value of unlinked receipts: approximately 2,266,521.53;
- last observed unlinked receipt date: 2026-08-08.

A sample unmatched receipt was header ID 178435, dated 2026-08-08, vendor ID 5 (AVENTA), invoice 4401809, 15 items, value 4,362.45, and legacy PO number 0.

The reconciliation queue shows recent unmatched receipt headers so the user can investigate them.

**Reason:** showing a blank supplier-performance metric would hide a material data-integrity problem. The queue makes the missing relationship visible.

**Important limitation:** no fill-rate or delivery-time metric is calculated from this data because the current linkage is not reliable enough. The application must not infer that `PoNo = 0` identifies a particular PO.

### 11. Expiry-date data quality and expiry-risk view

The dashboard now reads active expiry rows and separates data quality from operational risk.

The live inspection found:

- active expiry rows: 18,276;
- valid future-dated rows: 12,347;
- historical rows before 2000-01-01: 45;
- rows with missing expiry date: 0;
- rows flagged expired by the source: 0.

Some historical-looking dates from 1952–1962 were not marked expired by the source. Therefore the application does not treat the source `Expired` flag as sufficient proof of reliable expiry risk.

The expiry-risk query currently includes only records that are:

- active;
- future-dated;
- attached to an active product;
- associated with positive quantity on hand.

It returns up to 250 rows, ordered by days to expiry and then capital value. Each row includes product, department, vendor, expiry date, days to expiry, quantity on hand, unit cost, cost value, risk band, recent demand, estimated sell-through days, sell-through status, and local action fields.

Risk bands are currently:

- `URGENT`: 30 days or fewer;
- `NEAR_TERM`: 31–90 days;
- `PLAN`: more than 90 days.

Recent demand is calculated from the last 30 days of invoice detail. When demand is positive, estimated sell-through days are calculated as approximately `quantity on hand / (units sold in 30 days / 30)`, rounded up. The displayed statuses are:

- `NO_RECENT_DEMAND`;
- `LIKELY_TO_SELL`;
- `SELL_THROUGH_RISK`.

**Reason:** expiry management requires more than a date list. The user needs to see capital at risk and whether recent demand is likely to clear the inventory before expiry.

**Important limitation:** the current sell-through estimate is a simple planning heuristic. It does not yet account for seasonality, substitutions, promotions, pack sizes, batch-level on-hand quantity, returns, transfers, or demand uncertainty.

### 12. Local expiry action workflow

Added:

- `ExpiryActionStore.cs`;
- `IExpiryActionStore`;
- `LocalExpiryActionStore`;
- `ExpiryActionAnnotation`;
- `ExpiryActionInput`;
- `save-expiry-action` handling in `MainForm`;
- Manage action modal in the Expiry risk view.

Expiry action data is stored at:

`%LOCALAPPDATA%\InventoryDashboard\expiry-actions.json`

The user can set:

- status: `OPEN`, `IN_PROGRESS`, `DEFERRED`, or `RESOLVED`;
- owner;
- due date;
- notes.

The expiry table supports search, department, risk band, sell-through status, action status, pagination, CSV export, and summary counts for urgent items, near-term items, intervention-needed items, open/overdue follow-ups, and capital at risk.

**Reason:** an expiry alert needs an accountable next action. The workflow makes ownership and follow-up visible without writing unverified decisions into POS.

### 13. Management brief and cross-view navigation

The overview now surfaces the most important exceptions and links the user to the appropriate operational view. Overdue expiry follow-ups are included in the management brief. The navigation includes a dedicated Expiry risk view, with later menu positions shifted for Exceptions and Cycle count.

**Reason:** users should not need to inspect every table to discover urgent work.

## Local data files and ownership

| File | Purpose | Source of truth | Writes to POS? |
|---|---|---|---|
| `%LOCALAPPDATA%\InventoryDashboard\snapshots.json` | Dashboard trend snapshots | Local dashboard history | No |
| `%LOCALAPPDATA%\InventoryDashboard\governance.json` | Exception classifications and ownership | Local workpaper | No |
| `%LOCALAPPDATA%\InventoryDashboard\purchase-orders.json` | Local PO drafts and statuses | Local workpaper | No |
| `%LOCALAPPDATA%\InventoryDashboard\expiry-actions.json` | Expiry follow-up actions | Local workpaper | No |

These files should be treated as user operational data. Future work should consider backup, multi-user behavior, corruption recovery, retention, and whether they should eventually move to a controlled shared store.

## Verified live database schema observations

The following names and columns were observed through read-only SQL Server inspection. Their exact business semantics still require confirmation.

### Purchase-order headers: `dbo.tblPurchaseOrders`

Observed columns:

`PorderID int`, `PoRefNo nvarchar(12)`, `VendorID int`, `PoDate datetime`, `RequiredByDate datetime`, `CancleByDate datetime`, `Status nvarchar(10)`, `EnteredByID int`, `Note nvarchar(40)`, `CreatedAt nvarchar(35)`, `poTotalVi money`, `Tax money`, `Discount money`, `ActiveYn bit`, `PoNo int`.

### Purchase-order details: `dbo.tblPurchaseOrdDetails`

Observed columns:

`PoDetailsID`, `PorderID`, `ProductCode`, `Qty`, `Description`, `UnitCost`, `Discount`, `Tax`, `cf`, `Extended`, `Status`, `StoreID`, `ActiveYn`, `VendorPID`, `ExpiryFlag`.

### Receipt headers: `dbo.tblReceivedPurchase`

Observed columns:

`ID`, `PDate datetime`, `VendorID`, `VendorName`, `InvoiceNo numeric`, `NoItems int`, `PurchCost money`, `PurchVat money`, `PurchDiscount money`, `Post bit`, `PoNo int`.

### Receipt details: `dbo.tblReceivedPurchaseDetails`

Observed columns:

`ID`, `ProductCode`, `Description`, `Cost`, `Qty`, `Extended`, `Expiry`, `Tax`, `Disc`, `CalCost`, `CalVat`, `IsNew`, `ChgPrice`, `Post`, `SalesPrice1`, `RetPrice`, `Cfactor`, `QtyOrd`, `ItemClass`.

### Expiry rows: `dbo.tblExpiryProducts`

Observed columns:

`ID`, `VendorID`, `PurchaseDate`, `QtyPurchase`, `ProductCode`, `ExpiryDate`, `Warning`, `Expired`, `InvoiceNo`, `Disabled`.

### Product master: `dbo.tblProducts`

Observed fields include:

`ProductCode`, `ProductName`, `Inactive`, cost and retail fields, `VendorID`, `QuantityonPurchaseOrders`, `QuantityOnHand`, `MinimumStock`, `ReorderQuantity`, `PurchaseByQty`, `DepartmentID`, `ExpiryFlag`, `LastUnitCost`, `StockValue`, and `LpDate`.

### Vendor master: `dbo.tblVendors`

Observed fields include `VendorID`, `VendoRName`, contact fields, phone fields, and email fields.

### Demand sources

`dbo.tblInvoices` and `dbo.tblInvoiceDetails` are used by the current read-only query to estimate units sold in the most recent 30-day period.

`Vw_PurchaseReceiving` was observed as a product/vendor/department-oriented view. It should not automatically be treated as a receipt-event table or as proof of PO receipt linkage.

## Verified facts versus current assumptions

| Topic | Verified fact | Current application assumption or limitation |
|---|---|---|
| PO-to-receipt relationship | Both tables have `PoNo`; current live aggregate found zero positive-number links | `PoNo` may not be populated consistently, or another key may be required |
| Receipt `PoNo = 0` | Recent receipt headers contain zero | Zero is not interpreted as a valid specific PO |
| Expiry quality | 45 rows are before 2000-01-01 and source expired flags are all false in the aggregate | Historical dates are treated as suspect, not as trusted active expiry risk |
| Demand | Invoice tables provide a 30-day units-sold query | A 30-day average is only a simple planning estimate |
| On hand | Product master exposes `QuantityOnHand` | It may not be batch-specific enough for expiry sell-through decisions |
| Open orders | Product master exposes `QuantityonPurchaseOrders`; PO logic also uses available order data | Exact inclusion/exclusion rules for open, cancelled, and received orders need confirmation |
| Local PO status | Local store enforces a workflow | It does not represent a POS status or supplier acceptance |
| Supplier performance | POS PO and receipt data can be displayed | No honest delivery-time/fill-rate score is calculated until linkage is repaired |
| Reorder quantity | Product master exposes `MinimumStock`, `ReorderQuantity`, and `PurchaseByQty` | The exact priority and pack-size rules are not yet confirmed |

## Business context to confirm and extend

These are the highest-value questions for the next context update. Please fill in the answers when known.

### Database and environment

- What are the approved production, test, and development server/database names?
- Is the configured database a single store, a branch database, or a consolidated database?
- What does `StoreID` represent, and can one database contain multiple stores?
- Which timezone and business-day cutoff should be used for dates and demand windows?
- Are there database views, stored procedures, or application services that are the official supported integration path?

### Product and inventory semantics

- Is `QuantityOnHand` current and authoritative, and is it batch-specific?
- What exactly does `QuantityonPurchaseOrders` include: open only, all historical orders, or a manually maintained value?
- What are the authoritative rules for `Inactive`, `ExpiryFlag`, and discontinued items?
- Is `MinimumStock` a reorder point, minimum presentation stock, or another business threshold?
- Is `ReorderQuantity` a fixed order quantity, a target quantity, or a suggested increment?
- Is `PurchaseByQty` a pack/case multiple? If so, how should rounding work?
- Are quantities stored in selling units, purchase units, cases, or a mixture?
- How should substitutions, returns, transfers, damaged stock, and negative stock affect recommendations?

### Purchase-order semantics

- Is `PorderID` the internal header identity and `PoNo` the human-facing number, or is that interpretation wrong?
- Is `PoRefNo` generated by POS, entered by a user, or shared with a supplier?
- What are the authoritative values and meanings of POS `Status` and `ActiveYn`?
- What does `CancleByDate` mean operationally, including the spelling used by the legacy schema?
- Does `RequiredByDate` mean supplier delivery date, store-needed date, or internal review date?
- Which POS process creates a PO, and is there an approved API, stored procedure, or transaction sequence for creating one?
- Should the local PO builder eventually create a POS PO, or remain a planning/export tool?
- What approvals are required before a PO can be sent to a supplier?
- What should happen when a supplier, product, cost, or quantity changes between recommendation and submission?

### Receiving and reconciliation

- Why do current receipt headers contain `PoNo = 0`?
- Is there another receipt-to-PO key, such as invoice number, vendor invoice, detail identity, an audit table, or a hidden mapping table?
- Does `tblReceivedPurchaseDetails.ID` always equal the receipt header `ID`, and is that identity reused elsewhere?
- What does `QtyOrd` mean: ordered quantity, quantity received, or another quantity?
- What do `Post`, `IsNew`, `ChgPrice`, and `ItemClass` mean in the receiving workflow?
- Should partially received lines be calculated from receipt details, and how are over-receipts handled?
- Are receipt costs tax-inclusive, discount-inclusive, or neither?
- Which date should be used for supplier delivery performance: PO date, required-by date, receipt date, or posting date?

### Expiry and demand

- Are expiry rows batch-level records, purchase-line records, or product-level summaries?
- What is the meaning of `Warning`, `Expired`, and `Disabled` in the POS application?
- Should dates before 2000 be corrected, ignored, or shown for data cleanup?
- Is `QtyPurchase` the remaining quantity, the originally purchased quantity, or a historical quantity?
- Can one product have multiple expiry lots, and how should on-hand quantity be allocated across lots?
- Should demand be based on invoice date, posting date, sale date, or another field?
- Should demand include returns, transfers, prescriptions, or only completed sales?
- What action thresholds should be used for urgent and near-term expiry?
- What actions are expected: discount, return-to-vendor, transfer, quarantine, destroy, or another process?

### Local workflow and users

- Should local JSON workpapers be shared across users or machines?
- What roles may approve a PO, change a governance classification, or resolve an expiry action?
- Should local actions be auditable with user identity and immutable history?
- What retention and backup period is required?
- Which fields may be exported or printed for suppliers, and which are internal-only?

## Current verification status

The latest automated verification completed successfully:

- .NET build: 0 warnings and 0 errors;
- automated tests: 84 passed, 0 failed;
- JavaScript syntax check: `node --check wwwroot\app.js` passed;
- whitespace check: `git diff --check` reported no whitespace errors; existing line-ending warnings may appear because some files use CRLF;
- the desktop app was launched from `bin\Debug\net10.0-windows\InventoryDashboard.exe` and was verified as visible and responding during the preceding UI work.

Tests cover local stores, status transitions, service behavior, and dashboard contract payloads. Browser interaction behavior for the PO selection controls is currently covered by syntax/build verification rather than a full automated browser test.

## Recommended next safe phases

1. Confirm the business-context questions above, especially PO/receipt linkage and quantity units.
2. Add a read-only reconciliation report that lets an authorized user map unmatched receipt headers to POS POs, subject to approved matching rules.
3. Add browser-level tests for PO selection, filtered select-all, selected-first sorting, and the guarantee that hidden selected rows remain in the saved/exported PO.
4. Replace hard-coded replenishment and expiry thresholds with named, configurable policy values after the business definitions are confirmed.
5. Add a controlled audit trail and backup strategy for local workpapers.
6. Only after the supported POS integration path is identified should any write-back or PO-submission feature be designed. It must use parameterized, transactional, explicitly approved operations and have a dry-run mode.

## Change-safety rules for future work

- Keep POS queries read-only until a write-back requirement and supported integration path are confirmed.
- Do not infer field semantics from names alone, particularly `PoNo`, `Status`, `Expired`, `Warning`, `QtyOrd`, and `QuantityonPurchaseOrders`.
- Keep local planning and governance data clearly labeled as local and non-POS.
- Do not calculate supplier performance metrics when the underlying relationship is incomplete.
- Do not silently delete legacy source, generated data belonging to the user, or adjacent projects.
- Use parameterized SQL for any future database operation.
- Verify changes with build, tests, syntax checks, and a visible app launch where the UI is affected.
