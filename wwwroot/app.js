// Inventory & Sales Analytics Platform
// State Management
const state = {
  payload: null,
  view: 'overview',
  exception: 'negative',
  chartMetric: 'cost', // 'cost' | 'sales'
  testedTarget: null,
  drilldown: null,
  poCustomQuantities: {}, // ProductCode -> custom order qty
  poSelectedItems: {}, // ProductCode -> include in current PO
  poSelectedFirst: false,
  poReference: null,
  poStatus: null,
  tables: {
    sales: { sortCol: 'Revenue30', sortDir: 'desc', page: 1, pageSize: 50 },
    departments: { sortCol: 'CostValue', sortDir: 'desc', page: 1, pageSize: 50 },
    drilldown: { sortCol: 'CostValue', sortDir: 'desc', page: 1, pageSize: 50 },
    reorder: { sortCol: 'ReplenishmentPriority', sortDir: 'asc', page: 1, pageSize: 50 },
    pobuilder: { sortCol: 'SuggestedOrderCost', sortDir: 'desc', page: 1, pageSize: 50 },
    deadstock: { sortCol: 'CostValue', sortDir: 'desc', page: 1, pageSize: 50 },
    exceptions: { sortCol: 'CostValue', sortDir: 'asc', page: 1, pageSize: 50 },
    expiry: { sortCol: 'DaysToExpiry', sortDir: 'asc', page: 1, pageSize: 50 }
  }
};

const $ = selector => document.querySelector(selector);
const $$ = selector => [...document.querySelectorAll(selector)];
const money = value => new Intl.NumberFormat('en-US', { style: 'currency', currency: state.payload?.CurrencyCode || 'USD' }).format(Number(value || 0));
const integer = value => new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 }).format(Number(value || 0));
const decimal = value => new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 2 }).format(Number(value || 0));
const percent = value => `${(Number(value || 0) * 100).toFixed(1)}%`;
const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, char => ({ '&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;' }[char]));

// The host ships the derived queues as ordered ProductCode lists: repeating the rows cost about
// 27 MB of a 44 MB payload. Rehydrate them from Products so every view keeps the exact order the
// server computed, while the payload stays close to the size of the product list alone.
function hydrateQueues(payload) {
  if (!payload || !Array.isArray(payload.Products)) return payload;
  const byCode = new Map(payload.Products.map(product => [product.ProductCode, product]));
  const rows = codes => (Array.isArray(codes) ? codes.map(code => byCode.get(code)).filter(Boolean) : []);
  payload.NegativeStock = rows(payload.NegativeStockCodes);
  payload.Reorder = rows(payload.ReorderCodes);
  payload.Stockout = rows(payload.StockoutCodes);
  payload.DeadStock = rows(payload.DeadStockCodes);
  payload.FastMovers = rows(payload.FastMoverCodes);
  return payload;
}

// Host IPC Bridge
function send(command, data = {}) {
  window.chrome?.webview?.postMessage?.(JSON.stringify({ cmd: command, ...data }));
}

window.chrome?.webview?.addEventListener?.('message', event => {
  try {
    const message = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
    if (message?.Type) {
      handleHostMessage(message.Type, message.Data);
      return;
    }
    state.payload = hydrateQueues(message);
    renderDashboard();
  } catch {
    showError('The dashboard received an unreadable response. Refresh and try again.');
  }
});

function handleHostMessage(type, data) {
  if (type === 'dashboard-error') {
    showError(data?.Message || 'The dashboard could not be refreshed.');
    return;
  }
  if (type === 'open-settings') {
    openSettingsModal();
    if (data?.Prompt) {
      $('#connectionTestStatus').className = 'test-status failed';
      $('#connectionTestStatus').textContent = data.Prompt;
    }
    return;
  }
  if (type === 'diagnostics') {
    const set = (selector, text) => { const el = $(selector); if (el) el.textContent = text; };
    set('#diagVersion', data.Version || 'unknown');
    set('#diagTarget', `${data.Server || '?'} / ${data.Database || '?'}`);
    set('#diagConfigPath', data.ConfigPath || '(none found)');
    set('#diagLogDirectory', data.LogDirectory || '');
    set('#diagPayloadPath', data.PayloadPath || '');
    return;
  }
  if (type === 'connection-settings') {
    $('#serverInput').value = data.Server || '';
    $('#databaseInput').value = data.Database || '';
    setAuthMode(data.IntegratedSecurity ? 'windows' : 'sql');
    $('#userInput').value = data.Username || '';
    // The host never sends the stored password; a blank field means "keep the stored password".
    $('#passwordInput').value = '';
    $('#authenticationText').textContent = data.Authentication || 'Configured account';
    updateTargetSummary();
    resetConnectionTest();
    openSettingsModal();
    $('#serverInput').focus();
    return;
  }
  if (type === 'connection-test-result') {
    setConnectionBusy(false);
    const status = $('#connectionTestStatus');
    if (data.Success) {
      state.testedTarget = targetFromInputs();
      status.className = 'test-status success';
      status.textContent = `Connection successful: ${data.Server} / ${data.Database} responded in ${integer(data.ElapsedMilliseconds)} ms. Select Save and refresh to apply it.`;
      $('#saveSettingsBtn').disabled = false;
    } else {
      state.testedTarget = null;
      status.className = 'test-status failed';
      status.textContent = data.Error || 'The connection test failed.';
      $('#saveSettingsBtn').disabled = true;
    }
    return;
  }
  if (type === 'connection-save-result') {
    setConnectionBusy(false);
    if (data.Success) {
      closeSettings();
      setLoading(`Connected to ${data.Server} / ${data.Database}. Loading inventory & sales…`);
    } else {
      const status = $('#connectionTestStatus');
      status.className = 'test-status failed';
      status.textContent = data.Error || 'The settings could not be saved.';
    }
  }
  if (type === 'governance-save-result') {
    const status = $('#governanceStatus');
    if (data.Success) {
      status.className = 'test-status success';
      status.textContent = 'Saved locally. The dashboard is refreshing.';
      setTimeout(closeGovernance, 500);
    } else {
      status.className = 'test-status failed';
      status.textContent = data.Error || 'The annotation could not be saved.';
    }
  }
  if (type === 'expiry-action-save-result') {
    const status = $('#expiryActionStatusMessage');
    if (data.Success) {
      status.className = 'test-status success';
      status.textContent = 'Saved locally. The dashboard is refreshing.';
      setTimeout(closeExpiryAction, 500);
    } else {
      status.className = 'test-status failed';
      status.textContent = data.Error || 'The expiry action could not be saved.';
    }
  }
  if (type === 'po-save-result') {
    const status = $('#poLifecycleStatus');
    if (data.Success) {
      state.poReference = data.Reference;
      state.poStatus = data.Status;
      status.className = 'po-lifecycle-status success';
      status.textContent = `${data.Status === 'APPROVED' ? 'Approved' : 'Draft saved'}: ${data.Reference} • ${integer(data.TotalUnits)} units • ${money(data.TotalCost)}. Stored locally; not posted to the POS.`;
      renderPoBuilder();
    } else {
      status.className = 'po-lifecycle-status failed';
      status.textContent = data.Error || 'The purchase-order draft could not be saved.';
    }
  }
  if (type === 'po-status-result') {
    const status = $('#poLifecycleStatus');
    if (data.Success) {
      status.className = 'po-lifecycle-status success';
      status.textContent = `${data.Reference} status updated to ${String(data.Status).replaceAll('_', ' ')}.`;
    } else {
      status.className = 'po-lifecycle-status failed';
      status.textContent = data.Error || 'The purchase-order status could not be updated.';
    }
  }
}

// Lossless data loader
window.loadDataFile = async function loadDataFile() {
  // The host serves the payload from per-user storage on the reserved /payload/ path (nothing is
  // written into the install directory). A browser-only preview still falls back to data.json.
  const sources = ['https://payload.local/data.json', 'payload/data.json', 'data.json'];
  for (const source of sources) {
    try {
      const response = await fetch(`${source}?t=${Date.now()}`, { cache: 'no-store' });
      if (!response.ok) continue;
      state.payload = hydrateQueues(await response.json());
      renderDashboard();
      return;
    } catch {
      // try the next source
    }
  }
  showError('Inventory data could not be loaded: the dashboard payload was not available.');
};

function setLoading(message = 'Refreshing inventory & sales analytics…') {
  $('#connectionStatus').className = 'status-pill loading';
  $('#connectionStatus').innerHTML = '<i></i>Refreshing';
  $('#reportMeta').textContent = message;
  $('#refreshBtn').disabled = true;
}

function showError(message) {
  $('#errorBanner').hidden = false;
  $('#errorBanner').textContent = message;
  $('#connectionStatus').className = 'status-pill failed';
  $('#connectionStatus').innerHTML = '<i></i>Unavailable';
  $('#refreshBtn').disabled = false;
}

// Universal Sorting and Pagination Engine
function sortAndPaginate(rows, tableKey, tableSelector, paginationSelector, renderRowFn) {
  const tableConfig = state.tables[tableKey];
  const { sortCol, sortDir, page, pageSize } = tableConfig;

  // 1. Sort
  const sorted = [...rows].sort((a, b) => {
    let valA = a[sortCol];
    let valB = b[sortCol];
    if (valA == null && valB == null) return 0;
    if (valA == null) return sortDir === 'asc' ? -1 : 1;
    if (valB == null) return sortDir === 'asc' ? 1 : -1;
    if (typeof valA === 'string') {
      const res = valA.localeCompare(valB, undefined, { numeric: true, sensitivity: 'base' });
      return sortDir === 'asc' ? res : -res;
    }
    return sortDir === 'asc' ? valA - valB : valB - valA;
  });

  // 2. Paginate
  const total = sorted.length;
  const size = pageSize === 'all' ? total : Number(pageSize);
  const totalPages = Math.max(1, Math.ceil(total / (size || 1)));
  const currentPage = Math.min(Math.max(1, page), totalPages);
  tableConfig.page = currentPage;

  const startIdx = (currentPage - 1) * size;
  const endIdx = pageSize === 'all' ? total : Math.min(startIdx + size, total);
  const pageRows = sorted.slice(startIdx, endIdx);

  // 3. Render Table Header sort indicators
  const thList = $$( `${tableSelector} th.sortable` );
  thList.forEach(th => {
    th.classList.remove('sort-asc', 'sort-desc');
    if (th.dataset.sort === sortCol) {
      th.classList.add(sortDir === 'asc' ? 'sort-asc' : 'sort-desc');
    }
  });

  // 4. Render Rows
  const tbody = $(`${tableSelector} tbody`);
  if (tbody) {
    tbody.innerHTML = pageRows.length
      ? pageRows.map(renderRowFn).join('')
      : `<tr><td colspan="${thList.length || 11}" class="empty-state">No matching records found.</td></tr>`;
  }

  // 5. Render Pagination Controls
  const paginationEl = $(paginationSelector);
  if (paginationEl) {
    if (total === 0) {
      paginationEl.innerHTML = `<span>0 matching items</span>`;
      return;
    }
    paginationEl.innerHTML = `
      <span>Showing <strong>${integer(startIdx + 1)}</strong> to <strong>${integer(endIdx)}</strong> of <strong>${integer(total)}</strong> items</span>
      <div class="pagination-controls">
        <label>Per page:
          <select class="page-select" data-table="${tableKey}">
            <option value="25" ${pageSize == 25 ? 'selected' : ''}>25</option>
            <option value="50" ${pageSize == 50 ? 'selected' : ''}>50</option>
            <option value="100" ${pageSize == 100 ? 'selected' : ''}>100</option>
            <option value="250" ${pageSize == 250 ? 'selected' : ''}>250</option>
            <option value="all" ${pageSize === 'all' ? 'selected' : ''}>All</option>
          </select>
        </label>
        <button class="page-btn prev" data-table="${tableKey}" ${currentPage <= 1 ? 'disabled' : ''}>← Prev</button>
        <span>Page <strong>${currentPage}</strong> of <strong>${totalPages}</strong></span>
        <button class="page-btn next" data-table="${tableKey}" ${currentPage >= totalPages ? 'disabled' : ''}>Next →</button>
      </div>`;
  }
}

// Printed documents carry the buyer identity from the optional Organization section of
// appsettings.json. Blank values leave the print header with just the document title, so the
// output is organization-neutral by default.
function applyOrganization(payload) {
  const org = payload?.Organization || {};
  const name = String(org.Name || '').trim();
  const address = String(org.Address || '').trim();
  const phone = String(org.Phone || '').trim();

  ['#poPrintOrgName', '#countPrintOrgName'].forEach(selector => {
    const el = $(selector);
    if (!el) return;
    el.textContent = name;
    el.hidden = !name;
  });

  const setLine = (selector, text) => {
    const el = $(selector);
    if (!el) return;
    el.textContent = text;
    el.hidden = !text;
  };
  setLine('#poPrintBuyerName', name);
  setLine('#poPrintBuyerAddress', address);
  setLine('#poPrintBuyerPhone', phone ? `Tel: ${phone}` : '');
}

// Master Dashboard Render
function renderDashboard() {
  const payload = state.payload;
  $('#refreshBtn').disabled = false;
  if (!payload || payload.Error) {
    showError(payload?.Error ? `Inventory data error: ${payload.Error}` : 'No data received from SQL Server.');
    return;
  }

  $('#errorBanner').hidden = true;
  $('#warningBanner').hidden = !payload.Warning;
  $('#warningBanner').textContent = payload.Warning || '';
  $('#connectionStatus').className = 'status-pill connected';
  $('#connectionStatus').innerHTML = '<i></i>Live data';
  const generated = new Date(payload.GeneratedAt);
  const dataAsOf = payload.DataAsOf
    ? new Date(payload.DataAsOf).toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric' })
    : 'unknown';
  $('#reportMeta').textContent =
    `${payload.Server} / ${payload.Database} • sales data to ${dataAsOf} • refreshed ${generated.toLocaleString()}`;
  applyOrganization(payload);

  renderKpis(payload);
  renderManagementBrief(payload);
  renderDepartmentChart();
  renderTrends(payload);
  renderExpiryQuality(payload);
  renderHealth(payload);
  populateFilters(payload);

  // Only the visible view is re-rendered. Rendering all nine views on every refresh rebuilt the
  // 17k-row cycle-count sheet and every queue table while they were off-screen.
  renderActiveView();
}

function renderExpiryQuality(payload) {
  const callout = $('#expiryQualityCallout');
  if (!callout) return;
  const q = payload.ExpiryQuality || {};
  const active = Number(q.ActiveExpiryRows || 0);
  const historical = Number(q.HistoricalRows || 0);
  const missing = Number(q.MissingDateRows || 0);
  const usable = Number(q.ValidFutureRows || 0);
  const qualityIssue = historical > 0 || missing > 0;
  callout.className = qualityIssue ? 'inline-callout warning' : 'inline-callout success';
  callout.innerHTML = active === 0
    ? '<strong>No active expiry records found.</strong> Expiry monitoring cannot start until the POS has expiry data.'
    : `<strong>${integer(usable)} of ${integer(active)} active expiry rows have valid future dates.</strong> ${integer(historical)} historical date${historical === 1 ? '' : 's'} and ${integer(missing)} missing date${missing === 1 ? '' : 's'} require POS cleanup before expiry capital is trusted.`;
}

function getFilteredExpiryRows(payload) {
  const search = $('#expirySearch')?.value.trim().toLowerCase() || '';
  const department = $('#expiryDepartment')?.value || '';
  const risk = $('#expiryRisk')?.value || '';
  const sellThrough = $('#expirySellThrough')?.value || '';
  const actionStatus = $('#expiryActionFilter')?.value || '';
  const today = new Date(); today.setHours(0, 0, 0, 0);
  return (payload.ExpiryRisks || []).filter(row => {
    if (department && row.Department !== department) return false;
    if (risk && row.RiskBand !== risk) return false;
    if (sellThrough && row.SellThroughStatus !== sellThrough) return false;
    const overdue = row.ActionDueDate && new Date(row.ActionDueDate) < today && row.ActionStatus !== 'RESOLVED';
    if (actionStatus === 'OVERDUE' && !overdue) return false;
    if (actionStatus && actionStatus !== 'OVERDUE' && row.ActionStatus !== actionStatus) return false;
    if (search && !String(row.ProductCode).includes(search) && !row.ProductName.toLowerCase().includes(search) && !row.VendorName.toLowerCase().includes(search)) return false;
    return true;
  });
}

function renderExpiryRisk(payload) {
  const rows = getFilteredExpiryRows(payload);
  const today = new Date(); today.setHours(0, 0, 0, 0);
  const urgent = rows.filter(row => row.RiskBand === 'URGENT');
  const nearTerm = rows.filter(row => row.RiskBand === 'NEAR_TERM');
  const intervention = rows.filter(row => row.SellThroughStatus === 'SELL_THROUGH_RISK' || row.SellThroughStatus === 'NO_RECENT_DEMAND');
  const openActions = rows.filter(row => row.ActionStatus === 'OPEN' || row.ActionStatus === 'IN_PROGRESS');
  const overdueActions = rows.filter(row => row.ActionDueDate && new Date(row.ActionDueDate) < today && row.ActionStatus !== 'RESOLVED');
  const capital = rows.reduce((sum, row) => sum + Number(row.CostValue || 0), 0);
  const summary = $('#expirySummary');
  if (summary) summary.innerHTML = `<div><span>Tracked batches</span><strong>${integer(rows.length)}</strong></div><div><span>Urgent ≤30 days</span><strong class="text-danger">${integer(urgent.length)}</strong></div><div><span>Near-term ≤90 days</span><strong>${integer(nearTerm.length)}</strong></div><div><span>Intervention needed</span><strong>${integer(intervention.length)}</strong></div><div><span>Open follow-ups</span><strong>${integer(openActions.length)}</strong></div><div><span>Overdue follow-ups</span><strong class="text-danger">${integer(overdueActions.length)}</strong></div><div><span>Capital at risk</span><strong>${money(capital)}</strong></div>`;
  const body = $('#expiryTable tbody');
  if (!body) return;
  sortAndPaginate(rows, 'expiry', '#expiryTable', '#expiryPagination', row => `<tr>
    <td><span class="risk-badge ${row.RiskBand === 'URGENT' ? 'danger' : row.RiskBand === 'NEAR_TERM' ? 'warning' : 'neutral'}">${escapeHtml(row.RiskBand.replaceAll('_', ' '))}</span></td><td>${escapeHtml(row.ProductCode)}</td><td><strong>${escapeHtml(row.ProductName)}</strong></td><td>${escapeHtml(row.Department)}</td><td>${escapeHtml(row.VendorName)}</td><td>${new Date(row.ExpiryDate).toLocaleDateString()}</td><td class="number ${row.DaysToExpiry <= 30 ? 'text-danger' : ''}">${integer(row.DaysToExpiry)}</td><td class="number">${integer(row.QuantityOnHand)}</td><td class="number">${integer(row.UnitsSold30)}</td><td><span class="readiness-tag">${escapeHtml(row.SellThroughStatus.replaceAll('_', ' '))}${row.EstimatedSellThroughDays ? ` • ${integer(row.EstimatedSellThroughDays)}d` : ''}</span></td><td><button class="button secondary expiry-action-btn" data-record-id="${row.RecordID}">Manage${row.ActionStatus !== 'OPEN' || row.ActionOwner ? ` • ${escapeHtml(row.ActionStatus.replaceAll('_', ' '))}` : ''}</button>${row.ActionDueDate ? `<div class="table-subtext ${row.ActionDueDate && new Date(row.ActionDueDate) < today && row.ActionStatus !== 'RESOLVED' ? 'text-danger' : ''}">Due ${new Date(row.ActionDueDate).toLocaleDateString()}</div>` : ''}</td><td class="number"><strong>${money(row.CostValue)}</strong></td>
  </tr>`);
}

function renderTrends(payload) {
  const rows = payload.Trends?.Daily || [];
  const grid = $('#trendGrid');
  const meta = $('#trendMeta');
  if (!grid || !meta) return;

  meta.textContent = rows.length > 1
    ? `${integer(rows.length)} daily snapshots • local history`
    : 'Trend history begins after the first daily snapshot';

  const metrics = [
    ['Inventory cost', 'CostValue', value => money(value), 'primary'],
    ['30-day sales', 'SalesRevenue30', value => money(value), 'positive'],
    ['Stock-out SKUs', 'StockoutItemCount', value => integer(value), 'danger'],
    ['Dead-stock capital', 'DeadStockCostValue', value => money(value), 'warning']
  ];
  if (!rows.length) {
    grid.innerHTML = '<div class="trend-empty">No local snapshots are available yet. Refresh once per day to build a management trend.</div>';
    return;
  }

  const recent = rows.slice(-30);
  grid.innerHTML = metrics.map(([label, key, format, tone]) => {
    const values = recent.map(row => Number(row[key] || 0));
    const current = values.at(-1) || 0;
    const previous = values.length > 1 ? values.at(-2) : null;
    const delta = previous == null ? null : current - previous;
    const max = Math.max(...values, 1);
    const points = values.map((value, index) => {
      const x = values.length === 1 ? 2 : (index / (values.length - 1)) * 96 + 2;
      const y = 28 - (value / max) * 24;
      return `${x.toFixed(1)},${y.toFixed(1)}`;
    }).join(' ');
    const direction = delta == null ? 'First snapshot' : `${delta >= 0 ? '▲' : '▼'} ${format(Math.abs(delta))} vs prior day`;
    return `<div class="trend-card ${tone}">
      <div class="trend-card-head"><span>${label}</span><strong>${format(current)}</strong></div>
      <svg class="trend-spark" viewBox="0 0 100 30" role="img" aria-label="${escapeHtml(label)} trend"><polyline points="${points}" /></svg>
      <small>${escapeHtml(direction)}</small>
    </div>`;
  }).join('');
}

// 1. Executive Overview
function renderKpis(payload) {
  const k = payload.Kpi;
  const h = payload.Health;
  const cards = [
    ['Inventory cost', money(k.CostValue), 'VAT-exclusive book value', 'primary'],
    ['Retail value', money(k.RetailValue), 'Selling-price valuation', 'positive'],
    ['Potential margin', percent(h.MarginOnRetailPct), `${money(k.GrossMargin)} on stock • ${percent(h.GrossMarginPct)} markup on cost`, 'positive'],
    ['30-Day Sales', money(k.SalesRevenue30), `${integer(k.SalesUnits30)} units sold in 30d`, 'primary'],
    ['30-Day Realized Profit', money(k.SalesGrossProfit30), `${percent(h.RealizedSalesMarginPct30)} realized margin`, 'positive'],
    ['Replenishment capital', money(h.ReorderInvestment), `${integer(h.ReorderItemCount)} actionable SKUs`, 'warning'],
    ['Dead stock capital', money(h.DeadStockCostValue), `${integer(h.DeadStockItemCount)} dormant SKUs (90d)`, 'danger'],
    ['Stock availability', percent(k.ProductCount ? k.ProductsWithStock / k.ProductCount : 0), `${integer(k.ProductsWithStock)} of ${integer(k.ProductCount)} items`, 'neutral']
  ];
  $('#kpiGrid').classList.remove('skeleton-grid');
  $('#kpiGrid').innerHTML = cards.map(([label, value, detail, tone]) => `
    <article class="kpi-card ${tone}"><span>${escapeHtml(label)}</span><strong>${escapeHtml(value)}</strong><small>${escapeHtml(detail)}</small></article>`).join('');
}

function renderManagementBrief(payload) {
  const h = payload.Health;
  const items = [];

  if (h.CriticalStockoutCount > 0) {
    items.push({
      rank: '01', tone: 'critical',
      title: `${integer(h.CriticalStockoutCount)} fast-moving products are out of stock`,
      body: `Items with recorded 30-day sales currently have zero inventory on hand, resulting in direct lost pharmacy revenue.`,
      action: 'View velocity', view: 'sales'
    });
  }

  if (h.NegativeItemCount > 0) {
    items.push({
      rank: '02', tone: 'critical',
      title: `${integer(h.NegativeItemCount)} negative-stock SKUs require reconciliation`,
      body: `${integer(h.NegativeUnits)} units below zero distort valuation. Audit unposted receiving, dispensing, and sales corrections.`,
      action: 'Open exceptions', view: 'exceptions'
    });
  }

  if (h.RunoutRiskItemCount > 0) {
    items.push({
      rank: '03', tone: 'warning',
      title: `${integer(h.RunoutRiskItemCount)} active SKUs are at risk of stock-out (≤ 7 days cover)`,
      body: `Daily sales run-rates indicate these items will deplete within a week. Immediate replenishment recommended.`,
      action: 'Generate Supplier PO', view: 'pobuilder'
    });
  }

  if (h.DeadStockCostValue > 0) {
    items.push({
      rank: '04', tone: 'warning',
      title: `${money(h.DeadStockCostValue)} tied up in dead stock (0 sales in 90 days)`,
      body: `${integer(h.DeadStockItemCount)} products have inventory on hand but zero recent movement. Consider promotional markdowns or returns.`,
      action: 'Inspect dead stock', view: 'deadstock'
    });
  }

  const today = new Date(); today.setHours(0, 0, 0, 0);
  const overdueExpiry = (payload.ExpiryRisks || []).filter(row =>
    row.ActionDueDate && new Date(row.ActionDueDate) < today && row.ActionStatus !== 'RESOLVED');
  if (overdueExpiry.length > 0) {
    items.push({
      rank: '05', tone: 'critical',
      title: `${integer(overdueExpiry.length)} expiry follow-up${overdueExpiry.length === 1 ? '' : 's'} are overdue`,
      body: 'Review the assigned owner and complete the return, markdown, transfer, or sell-through action recorded for each batch.',
      action: 'Open expiry risk', view: 'expiry'
    });
  }

  items.push({
    rank: '06', tone: 'info',
    title: `${h.TopDepartment} carries ${percent(h.TopDepartmentSharePct)} of total inventory investment`,
    body: `Concentrated working capital requires strict cycle counts and purchasing oversight.`,
    action: 'View departments', view: 'departments'
  });

  $('#managementBrief').classList.remove('skeleton-block');
  $('#managementBrief').innerHTML = items.slice(0, 4).map(item => `
    <div class="brief-item"><span class="brief-rank ${item.tone}">${item.rank}</span><div><h3>${escapeHtml(item.title)}</h3><p>${escapeHtml(item.body)}</p></div><button data-go-view="${item.view}">${escapeHtml(item.action)} →</button></div>`).join('');
}

function renderDepartmentChart() {
  const payload = state.payload;
  if (!payload) return;
  const metric = state.chartMetric;
  const depts = payload.Departments || [];
  const sorted = [...depts].filter(d => (metric === 'cost' ? d.CostValue : d.SalesRevenue30) > 0)
    .sort((a,b) => (metric === 'cost' ? b.CostValue - a.CostValue : b.SalesRevenue30 - a.SalesRevenue30))
    .slice(0, 7);

  const maxVal = Math.max(...sorted.map(d => metric === 'cost' ? d.CostValue : d.SalesRevenue30), 1);
  $('#departmentChart').classList.remove('skeleton-block');
  $('#departmentChart').innerHTML = sorted.length ? sorted.map(d => {
    const val = metric === 'cost' ? d.CostValue : d.SalesRevenue30;
    return `
      <div class="bar-row" data-dept="${escapeHtml(d.Department)}" title="View all ${escapeHtml(d.Department)} items">
        <div><span>${escapeHtml(d.Department)}</span><strong>${money(val)}</strong></div>
        <div class="bar-track"><i style="width:${Math.max(2, val / maxVal * 100).toFixed(1)}%"></i></div>
      </div>`;
  }).join('') : '<div class="empty-state">No positive values available.</div>';
}

function renderHealth(payload) {
  const h = payload.Health;
  const cards = [
    ['Negative stock', integer(h.NegativeItemCount), `${integer(h.NegativeUnits)} unit deficit`, 'critical'],
    ['Critical stock-out', integer(h.CriticalStockoutCount), '0 stock on active movers', 'critical'],
    ['Run-out risk (≤7d)', integer(h.RunoutRiskItemCount), 'Imminent stock depletion', 'warning'],
    ['Reorder queue', integer(h.ReorderItemCount), 'At or below minimum', 'info'],
    ['Dead stock (90d)', integer(h.DeadStockItemCount), money(h.DeadStockCostValue), 'purple'],
    ['Class A SKUs', integer(h.ClassAItemCount), `${percent(h.ClassACostSharePct)} total capital`, 'info']
  ];
  $('#healthGrid').classList.remove('skeleton-grid');
  $('#healthGrid').innerHTML = cards.map(([label, value, detail, tone]) => `
    <div class="health-card"><i class="health-dot ${tone}"></i><div><span>${label}</span><strong>${value}</strong><small>${detail}</small></div></div>`).join('');
}

// Dropdown Populate
function populateFilters(payload) {
  const depts = [...new Set((payload.Products || []).map(p => p.Department).filter(Boolean))].sort();
  const deptOptions = depts.map(d => `<option value="${escapeHtml(d)}">${escapeHtml(d)}</option>`).join('');
  for (const sel of [$('#salesDepartment'), $('#reorderDepartment'), $('#deadstockDepartment'), $('#exceptionDepartment'), $('#expiryDepartment'), $('#countDepartment'), $('#poDeptSelect')]) {
    if (!sel) continue;
    const curr = sel.value;
    sel.innerHTML = `<option value="">All departments</option>${deptOptions}`;
    sel.value = curr;
  }

  // Populate Vendors
  const vendors = payload.Vendors || [];
  const vendorOptions = vendors.map(v => `<option value="${escapeHtml(v.VendorName)}">${escapeHtml(v.VendorName)} (${v.ReorderItemCount} items • ${money(v.TotalOrderCost)})</option>`).join('');
  const poVendorSel = $('#poVendorSelect');
  if (poVendorSel) {
    const curr = poVendorSel.value;
    poVendorSel.innerHTML = `<option value="">All Suppliers</option>${vendorOptions}`;
    poVendorSel.value = curr;
  }
}

// Helpers for Status Chips
function abcBadge(cls) {
  const c = (cls || 'C').toUpperCase();
  return `<span class="abc-badge abc-${c.toLowerCase()}">${c}</span>`;
}

function velocityChip(status) {
  const s = status || 'OPTIMAL';
  const labels = {
    'CRITICAL_OUT': 'Critical Out',
    'RUNOUT_RISK': 'Runout ≤7d',
    'LOW_COVER': 'Low Cover ≤14d',
    'OPTIMAL': 'Optimal',
    'OVERSTOCKED': 'Overstocked',
    'DEAD_STOCK': 'Dead Stock',
    'STOCKOUT': 'Stock-out',
    'NEGATIVE': 'Negative'
  };
  return `<span class="vel-chip ${s.toLowerCase()}">${labels[s] || s}</span>`;
}

// 2. Sales & Velocity View
function renderSales() {
  const payload = state.payload;
  if (!payload) return;
  const search = $('#salesSearch').value.trim().toLowerCase();
  const dept = $('#salesDepartment').value;
  const abc = $('#salesAbc').value;
  const cover = $('#salesCover').value;

  const rows = (payload.Products || []).filter(p => {
    if (dept && p.Department !== dept) return false;
    if (abc && p.AbcClass !== abc) return false;
    if (cover && p.VelocityStatus !== cover) return false;
    if (search && !String(p.ProductCode).includes(search) && !p.ProductName.toLowerCase().includes(search) && !p.Barcode.toLowerCase().includes(search)) return false;
    return true;
  });

  const tot30Rev = rows.reduce((s, r) => s + r.Revenue30, 0);
  const tot30Profit = rows.reduce((s, r) => s + r.GrossProfit30, 0);
  const runouts = rows.filter(r => r.VelocityStatus === 'RUNOUT_RISK' || r.VelocityStatus === 'CRITICAL_OUT').length;

  $('#salesSummary').innerHTML = `
    <div><span>Matching SKUs</span><strong>${integer(rows.length)}</strong></div>
    <div><span>30-Day Sales</span><strong>${money(tot30Rev)}</strong></div>
    <div><span>30-Day Realized Profit</span><strong>${money(tot30Profit)}</strong> (${tot30Rev ? percent(tot30Profit/tot30Rev) : '0%'})</div>
    <div><span>Runout / Critical Stock</span><strong class="${runouts ? 'text-danger' : ''}">${integer(runouts)}</strong></div>`;

  sortAndPaginate(rows, 'sales', '#salesTable', '#salesPagination', row => {
    const coverText = row.DaysOfCover != null ? (row.DaysOfCover > 365 ? '>365d' : `${row.DaysOfCover}d`) : '—';
    return `<tr>
      <td>${abcBadge(row.AbcClass)}</td>
      <td>${velocityChip(row.VelocityStatus)}</td>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td>${escapeHtml(row.Department)}</td>
      <td class="number ${row.QOH < 0 ? 'text-danger' : ''}">${integer(row.QOH)}</td>
      <td class="number">${integer(row.UnitsSold30)}</td>
      <td class="number">${money(row.Revenue30)}</td>
      <td class="number text-success">${money(row.GrossProfit30)}</td>
      <td class="number">${decimal(row.DailyVelocity)}/d</td>
      <td class="number"><strong>${coverText}</strong></td>
      <td class="number">${money(row.CostValue)}</td>
    </tr>`;
  });
}

// 3. Department Performance View
function renderDepartments() {
  const payload = state.payload;
  if (!payload) return;
  const departments = payload.Departments || [];

  sortAndPaginate(departments, 'departments', '#departmentTable', '#departmentCount', d => {
    const exceptions = d.NegativeItems + d.StockoutItems;
    return `<tr>
      <td><button class="dept-link" data-dept="${escapeHtml(d.Department)}">${escapeHtml(d.Department)}</button></td>
      <td class="number">${integer(d.Products)}</td>
      <td class="number">${integer(d.UnitsOnHand)}</td>
      <td class="number">${money(d.CostValue)}</td>
      <td class="number">${money(d.RetailValue)}</td>
      <td class="number">${money(d.GrossMargin)}</td>
      <td class="number">${money(d.SalesRevenue30)}</td>
      <td class="number text-success">${money(d.SalesProfit30)}</td>
      <td class="number"><span class="count-badge ${exceptions ? 'alert' : ''}">${integer(exceptions)}</span></td>
    </tr>`;
  });

  if (!state.drilldown) {
    $('#departmentPanel').hidden = false;
    $('#drilldownPanel').hidden = true;
    return;
  }

  $('#departmentPanel').hidden = true;
  $('#drilldownPanel').hidden = false;
  const deptProducts = (payload.Products || []).filter(p => p.Department === state.drilldown);
  const search = $('#drilldownSearch').value.trim().toLowerCase();
  const rows = deptProducts.filter(p => !search || String(p.ProductCode).includes(search) || p.ProductName.toLowerCase().includes(search));

  const units = rows.reduce((s, r) => s + r.QOH, 0);
  const cost = rows.reduce((s, r) => s + r.CostValue, 0);
  const sales30 = rows.reduce((s, r) => s + r.Revenue30, 0);

  $('#drilldownTitle').textContent = `${state.drilldown} items`;
  $('#drilldownSummary').innerHTML = `
    <div><span>Products</span><strong>${integer(rows.length)}</strong></div>
    <div><span>Units on Hand</span><strong>${integer(units)}</strong></div>
    <div><span>Cost Value</span><strong>${money(cost)}</strong></div>
    <div><span>30-Day Sales</span><strong>${money(sales30)}</strong></div>`;

  sortAndPaginate(rows, 'drilldown', '#drilldownTable', '#drilldownPagination', row => {
    const coverText = row.DaysOfCover != null ? `${row.DaysOfCover}d` : '—';
    return `<tr>
      <td>${abcBadge(row.AbcClass)}</td>
      <td>${velocityChip(row.VelocityStatus)}</td>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td class="number ${row.QOH < 0 ? 'text-danger' : ''}">${integer(row.QOH)}</td>
      <td class="number">${integer(row.MinStock)}</td>
      <td class="number">${decimal(row.DailyVelocity)}/d</td>
      <td class="number">${coverText}</td>
      <td class="number">${money(row.UnitCost)}</td>
      <td class="number">${money(row.UnitRetail)}</td>
      <td class="number">${money(row.CostValue)}</td>
      <td class="number">${money(row.Revenue30)}</td>
    </tr>`;
  });
}

// 4. Replenishment View
function renderReplenishment() {
  const payload = state.payload;
  if (!payload) return;
  const search = $('#reorderSearch').value.trim().toLowerCase();
  const dept = $('#reorderDepartment').value;
  const abc = $('#reorderAbc').value;
  const action = $('#reorderAction')?.value || '';

  const rows = (payload.Reorder || []).filter(p => {
    if (dept && p.Department !== dept) return false;
    if (abc && p.AbcClass !== abc) return false;
    if (action && p.ReplenishmentAction !== action) return false;
    if (search && !String(p.ProductCode).includes(search) && !p.ProductName.toLowerCase().includes(search)) return false;
    return true;
  });

  const investment = rows.reduce((s, r) => s + r.RecommendedOrderCost, 0);
  const retail = rows.reduce((s, r) => s + r.RecommendedOrderQty * r.UnitRetail, 0);
  const immediate = rows.filter(r => r.ReplenishmentAction === 'ORDER_NOW' || r.ReplenishmentAction === 'RECONCILE_NEGATIVE').length;

  $('#replenishmentSummary').innerHTML = `
    <div><span>Actionable SKUs</span><strong>${integer(rows.length)}</strong></div>
    <div><span>Order now / reconcile</span><strong>${integer(immediate)}</strong></div>
    <div><span>Estimated Investment</span><strong>${money(investment)}</strong></div>
    <div><span>Retail Opportunity</span><strong>${money(retail)}</strong></div>
    <div><span>Gross Profit Potential</span><strong>${money(retail - investment)}</strong></div>`;

  sortAndPaginate(rows, 'reorder', '#reorderTable', '#reorderPagination', row => {
    const isUrgent = row.ReplenishmentAction === 'ORDER_NOW' || row.ReplenishmentAction === 'RECONCILE_NEGATIVE';
    const coverText = row.DaysOfCoverIncludingOnOrder != null ? `${row.DaysOfCoverIncludingOnOrder}d` : '—';
    const stockoutText = row.ProjectedStockoutDate ? new Date(row.ProjectedStockoutDate).toLocaleDateString() : '—';
    const actionText = String(row.ReplenishmentAction || 'COVERED').replaceAll('_', ' ');
    return `<tr>
      <td><span class="priority ${isUrgent ? 'high' : 'medium'}">${escapeHtml(actionText)}</span></td>
      <td>${abcBadge(row.AbcClass)}</td>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td>${escapeHtml(row.Department)}</td>
      <td class="number ${row.QOH <= 0 ? 'text-danger' : ''}">${integer(row.QOH)}</td>
      <td class="number">${integer(row.MinStock)}</td>
      <td class="number">${decimal(row.DailyVelocity)}/d</td>
      <td class="number"><strong>${coverText}</strong></td>
      <td>${stockoutText}</td>
      <td class="number"><strong>${integer(row.RecommendedOrderQty)}</strong></td>
      <td class="number">${money(row.RecommendedOrderCost)}</td>
      <td class="number">${money(row.RecommendedOrderQty * row.UnitRetail)}</td>
    </tr>`;
  });
}

// 5. Supplier PO Generator (NEW!)
function computePoItemOrderQty(item, packRounding) {
  if (state.poCustomQuantities[item.ProductCode] !== undefined) {
    return Math.max(0, Number(state.poCustomQuantities[item.ProductCode]) || 0);
  }
  let baseQty = item.RecommendedOrderQty > 0 ? item.RecommendedOrderQty : item.SuggestedDynamicOrderQty;
  if (baseQty <= 0) baseQty = Math.max(1, item.MinStock - item.QOH);
  if (packRounding && item.PurchaseByQty > 1) {
    baseQty = Math.ceil(baseQty / item.PurchaseByQty) * item.PurchaseByQty;
  }
  return baseQty;
}

function getPoCandidates() {
  const payload = state.payload;
  if (!payload) return [];
  const vendorName = $('#poVendorSelect')?.value || '';
  const dept = $('#poDeptSelect')?.value || '';
  const search = $('#poSearch')?.value.trim().toLowerCase() || '';
  const packRounding = $('#poPackRounding')?.checked ?? true;

  const baseItems = (payload.Reorder || []).filter(p => {
    if (vendorName && p.VendorName !== vendorName) return false;
    if (dept && p.Department !== dept) return false;
    if (search && !String(p.ProductCode).includes(search) && !p.ProductName.toLowerCase().includes(search) && !p.Barcode.toLowerCase().includes(search)) return false;
    return true;
  });

  return baseItems.map(item => {
    const orderQty = computePoItemOrderQty(item, packRounding);
    const lineCost = orderQty * item.UnitCost;
    const lineRetail = orderQty * item.UnitRetail;
    return {
      ...item,
      Selected: state.poSelectedItems[item.ProductCode] !== false,
      SelectionOrder: state.poSelectedItems[item.ProductCode] !== false ? 0 : 1,
      OrderQty: orderQty,
      LineCost: lineCost,
      LineRetail: lineRetail
    };
  });
}

function getPoItems() {
  const view = $('#poSelectionView')?.value || 'all';
  let items = getPoCandidates();
  if (view === 'selected') items = items.filter(item => item.Selected);
  if (view === 'unselected') items = items.filter(item => !item.Selected);
  return items;
}

function getSelectedPoItems() {
  return getPoCandidates().filter(item => item.Selected && item.OrderQty > 0);
}

function renderPoBuilder() {
  const payload = state.payload;
  if (!payload) return;

  const vendorName = $('#poVendorSelect')?.value || '';
  const vendorMeta = (payload.Vendors || []).find(v => v.VendorName === vendorName);

  const items = getPoItems();
  const selectedItems = items.filter(item => item.Selected && item.OrderQty > 0);
  const selectionButton = $('#poToggleSelectionBtn');
  if (selectionButton) {
    const allSelected = items.length > 0 && items.every(item => item.Selected);
    selectionButton.textContent = allSelected ? 'Unselect all visible' : 'Select all visible';
    selectionButton.disabled = items.length === 0;
  }
  const sortSelectionButton = $('#poSortSelectedBtn');
  if (sortSelectionButton) sortSelectionButton.textContent = state.poSelectedFirst ? 'Default order' : 'Selected first';
  const totalUnits = selectedItems.reduce((s, r) => s + r.OrderQty, 0);
  const totalCost = selectedItems.reduce((s, r) => s + r.LineCost, 0);
  const totalRetail = selectedItems.reduce((s, r) => s + r.LineRetail, 0);
  const totalPacks = selectedItems.reduce((s, r) => s + (r.PurchaseByQty > 1 ? Math.ceil(r.OrderQty / r.PurchaseByQty) : r.OrderQty), 0);
  const expiryByProduct = new Map((payload.ExpiryRisks || []).map(row => [String(row.ProductCode), row]));
  const expiryExposure = selectedItems.filter(row => expiryByProduct.has(String(row.ProductCode)));
  const severeExpiry = expiryExposure.filter(row => {
    const expiry = expiryByProduct.get(String(row.ProductCode));
    return expiry?.RiskBand === 'URGENT' || expiry?.SellThroughStatus === 'SELL_THROUGH_RISK' || expiry?.SellThroughStatus === 'NO_RECENT_DEMAND';
  });

  // Summary Strip
  $('#poSummaryStrip').innerHTML = `
    <div><span>Selected PO Lines</span><strong>${integer(selectedItems.length)}</strong></div>
    <div><span>Total Order Quantity</span><strong>${integer(totalUnits)} units</strong> (${integer(totalPacks)} packs)</div>
    <div><span>Total PO Investment</span><strong class="text-success">${money(totalCost)}</strong></div>
    <div><span>Retail Value</span><strong>${money(totalRetail)}</strong></div>`;
  const expiryCallout = $('#poExpiryCallout');
  if (expiryCallout) {
    expiryCallout.hidden = expiryExposure.length === 0;
    expiryCallout.className = severeExpiry.length ? 'inline-callout warning' : 'inline-callout success';
    expiryCallout.innerHTML = severeExpiry.length
      ? `<strong>Review ${integer(severeExpiry.length)} proposed line${severeExpiry.length === 1 ? '' : 's'} before ordering.</strong> Existing stock has urgent expiry or sell-through risk; consider selling through, returning, or reducing the order.`
      : `<strong>${integer(expiryExposure.length)} proposed line${expiryExposure.length === 1 ? '' : 's'} has expiry exposure.</strong> Confirm the order will sell through before expiry.`;
  }

  // Print Header Info
  const now = new Date();
  const refCode = vendorMeta?.VendorID ? `V${vendorMeta.VendorID}` : 'ALL';
  const refNo = state.poReference || `PO-${now.getFullYear()}${(now.getMonth()+1).toString().padStart(2,'0')}${now.getDate().toString().padStart(2,'0')}-${refCode}`;

  $('#poPrintRefNo').textContent = refNo;
  $('#poPrintDate').textContent = now.toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric' });
  $('#poPrintCurrency').textContent = payload.CurrencyCode || 'TTD';
  $('#poPrintVendorName').textContent = vendorName || 'All Configured Suppliers';
  $('#poPrintVendorContact').textContent = vendorMeta?.Contact ? `Attn: ${vendorMeta.Contact}` : '';
  $('#poPrintVendorPhone').textContent = vendorMeta?.Phone ? `Tel: ${vendorMeta.Phone}` : '';
  $('#poPrintVendorEmail').textContent = vendorMeta?.Email ? `Email: ${vendorMeta.Email}` : '';

  $('#poTotalUnits').textContent = `${integer(totalUnits)} units`;
  $('#poTotalCost').textContent = money(totalCost);

  // Sort and Paginate Table
  sortAndPaginate(items, 'pobuilder', '#poTable', '#poPagination', row => {
    return `<tr>
      <td><label class="po-select-label"><input type="checkbox" class="po-select" data-code="${row.ProductCode}" ${row.Selected ? 'checked' : ''}><span class="sr-only">Include ${escapeHtml(row.ProductName)}</span></label></td>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td>${escapeHtml(row.Barcode || '—')}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td>${escapeHtml(row.Department)}</td>
      <td class="number">${row.PurchaseByQty > 1 ? `x${row.PurchaseByQty}` : '1'}</td>
      <td class="number ${row.QOH <= 0 ? 'text-danger' : ''}">${integer(row.QOH)}</td>
      <td class="number">${integer(row.MinStock)}</td>
      <td class="number">
        <input type="number" class="qty-input" data-code="${row.ProductCode}" data-unit-cost="${row.UnitCost}" data-unit-retail="${row.UnitRetail}" value="${row.OrderQty}" min="0" step="${row.PurchaseByQty > 1 ? row.PurchaseByQty : 1}" ${row.Selected ? '' : 'disabled'}>
      </td>
      <td class="number">${money(row.UnitCost)}</td>
      <td class="number po-line-cost"><strong>${row.Selected ? money(row.LineCost) : '—'}</strong></td>
      <td class="number po-line-retail">${row.Selected ? money(row.LineRetail) : '—'}</td>
    </tr>`;
  });
  renderPurchaseOrderHistory(payload);
  renderSupplierScorecard(payload);
  renderSupplierReceipts(payload);
  renderReceiptExceptions(payload);
  renderPosPurchaseOrders(payload);
}

function statusOptions(status) {
  const options = {
    DRAFT: ['DRAFT', 'APPROVED', 'CANCELLED'],
    APPROVED: ['APPROVED', 'SUBMITTED', 'CANCELLED'],
    SUBMITTED: ['SUBMITTED', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CANCELLED'],
    PARTIALLY_RECEIVED: ['PARTIALLY_RECEIVED', 'RECEIVED'],
    RECEIVED: ['RECEIVED'],
    CANCELLED: ['CANCELLED']
  };
  return (options[status] || [status]).map(value =>
    `<option value="${value}" ${value === status ? 'selected' : ''}>${value.replaceAll('_', ' ')}</option>`).join('');
}

function renderPurchaseOrderHistory(payload) {
  const body = $('#poHistoryTable tbody');
  if (!body) return;
  const rows = payload.PurchaseOrders || [];
  body.innerHTML = rows.length ? rows.map(row => `<tr>
    <td><strong>${escapeHtml(row.Reference)}</strong></td>
    <td>${escapeHtml(row.VendorName)}</td>
    <td><select class="po-status-select" data-reference="${escapeHtml(row.Reference)}">${statusOptions(row.Status)}</select></td>
    <td>${new Date(row.CreatedAt).toLocaleDateString()}</td>
    <td>${new Date(row.UpdatedAt).toLocaleString()}</td>
    <td class="number">${integer(row.TotalUnits)}</td>
    <td class="number">${money(row.TotalCost)}</td>
  </tr>`).join('') : '<tr><td colspan="7" class="empty-state">No local purchase orders have been saved for this database.</td></tr>';
}

function renderSupplierScorecard(payload) {
  const body = $('#supplierScorecardTable tbody');
  if (!body) return;

  const scorecards = new Map();
  for (const order of payload.PurchaseOrders || []) {
    const key = `${order.VendorID || ''}|${order.VendorName || 'Unknown supplier'}`;
    if (!scorecards.has(key)) scorecards.set(key, { name: order.VendorName || 'Unknown supplier', orders: 0, open: 0, submitted: 0, received: 0, openValue: 0, spend: 0 });
    const scorecard = scorecards.get(key);
    const status = order.Status || 'DRAFT';
    const terminal = status === 'RECEIVED' || status === 'CANCELLED';
    scorecard.orders += 1;
    scorecard.open += terminal ? 0 : 1;
    scorecard.submitted += status === 'SUBMITTED' || status === 'PARTIALLY_RECEIVED' ? 1 : 0;
    scorecard.received += status === 'RECEIVED' ? 1 : 0;
    scorecard.openValue += terminal ? 0 : Number(order.TotalCost || 0);
    scorecard.spend += Number(order.TotalCost || 0);
  }

  const rows = [...scorecards.values()].sort((a, b) => b.openValue - a.openValue || b.spend - a.spend || a.name.localeCompare(b.name));
  body.innerHTML = rows.length ? rows.map(row => `<tr>
    <td><strong>${escapeHtml(row.name)}</strong></td><td class="number">${integer(row.orders)}</td><td class="number">${integer(row.open)}</td><td class="number">${integer(row.submitted)}</td><td class="number">${integer(row.received)}</td><td class="number">${money(row.openValue)}</td><td class="number">${money(row.spend)}</td><td><span class="readiness-tag">Local PO lifecycle</span></td>
  </tr>`).join('') : '<tr><td colspan="8" class="empty-state">Save a local purchase order to begin supplier performance tracking.</td></tr>';
}

function renderSupplierReceipts(payload) {
  const body = $('#supplierReceiptsTable tbody');
  if (!body) return;
  const linkage = payload.ReceiptLinkage || {};
  const callout = $('#receiptLinkageCallout');
  if (callout) {
    const total = Number(linkage.TotalReceiptCount || 0);
    const linked = Number(linkage.LinkedReceiptCount || 0);
    const unlinked = Number(linkage.UnlinkedReceiptCount || 0);
    callout.innerHTML = total === 0
      ? '<strong>No POS receipt headers found.</strong> Supplier delivery metrics are waiting for receiving history.'
      : `<strong>${integer(linked)} of ${integer(total)} receipt headers are linked to a POS PO.</strong> ${integer(unlinked)} receipt${unlinked === 1 ? '' : 's'} cannot be matched${unlinked ? `; ${money(linkage.UnlinkedReceiptValue || 0)} of receipt value remains unlinked` : ''}.`;
    callout.className = unlinked ? 'inline-callout warning' : 'inline-callout success';
  }
  const rows = payload.SupplierPerformance || [];
  body.innerHTML = rows.length ? rows.map(row => {
    const coverage = row.PurchaseOrderCount ? row.OrdersWithReceipts / row.PurchaseOrderCount : 0;
    return `<tr>
      <td><strong>${escapeHtml(row.VendorName)}</strong></td><td class="number">${integer(row.PurchaseOrderCount)}</td><td class="number">${integer(row.OrdersWithReceipts)} <span class="table-subtext">(${percent(coverage)})</span></td><td class="number">${integer(row.ReceiptCount)}</td><td class="number">${money(row.OrderedValue)}</td><td class="number">${money(row.ReceivedValue)}</td><td>${row.LastReceiptDate ? new Date(row.LastReceiptDate).toLocaleDateString() : 'No receipt linked'}</td>
    </tr>`;
  }).join('') : '<tr><td colspan="7" class="empty-state">No POS purchase orders were found for this database.</td></tr>';
}

function renderReceiptExceptions(payload) {
  const body = $('#receiptExceptionsTable tbody');
  if (!body) return;
  const rows = payload.ReceiptExceptions || [];
  body.innerHTML = rows.length ? rows.map(row => `<tr>
    <td><strong>#${integer(row.ReceiptID)}</strong></td><td>${new Date(row.ReceiptDate).toLocaleDateString()}</td><td>${escapeHtml(row.VendorName)}</td><td>${escapeHtml(String(row.InvoiceNumber || '—'))}</td><td class="number">${integer(row.ItemCount)}</td><td class="number">${money(row.PurchaseValue)}</td><td class="number">${integer(row.LegacyPoNumber)}</td><td><span class="readiness-tag">Reconcile in POS</span></td>
  </tr>`).join('') : '<tr><td colspan="8" class="empty-state">No unmatched receipt headers were found.</td></tr>';
}

function renderPosPurchaseOrders(payload) {
  const body = $('#posPurchaseOrdersTable tbody');
  if (!body) return;
  const rows = payload.PosPurchaseOrders || [];
  body.innerHTML = rows.length ? rows.map(row => `<tr>
    <td><strong>${escapeHtml(row.Reference || `PO #${row.LegacyPoNumber}`)}</strong></td><td>${escapeHtml(row.VendorName)}</td><td>${row.OrderDate ? new Date(row.OrderDate).toLocaleDateString() : '—'}</td><td>${row.RequiredByDate ? new Date(row.RequiredByDate).toLocaleDateString() : '—'}</td><td class="number">${money(row.OrderedValue)}</td><td class="number">${integer(row.ReceiptCount)}</td><td>${row.LastReceiptDate ? new Date(row.LastReceiptDate).toLocaleDateString() : 'No receipt linked'}</td><td><span class="readiness-tag ${row.ReceiptCount ? '' : 'warning'}">${row.ReceiptCount ? 'Linked' : 'Needs reconciliation'}</span></td>
  </tr>`).join('') : '<tr><td colspan="8" class="empty-state">No POS purchase orders were found.</td></tr>';
}

function updatePoTotalsOnly() {
  const payload = state.payload;
  if (!payload) return;
  const selectedItems = getSelectedPoItems();
  const totalUnits = selectedItems.reduce((s, r) => s + r.OrderQty, 0);
  const totalCost = selectedItems.reduce((s, r) => s + r.LineCost, 0);
  const totalRetail = selectedItems.reduce((s, r) => s + r.LineRetail, 0);
  const totalPacks = selectedItems.reduce((s, r) => s + (r.PurchaseByQty > 1 ? Math.ceil(r.OrderQty / r.PurchaseByQty) : r.OrderQty), 0);

  const summaryStrip = $('#poSummaryStrip');
  if (summaryStrip) {
    summaryStrip.innerHTML = `
      <div><span>Selected PO Lines</span><strong>${integer(selectedItems.length)}</strong></div>
      <div><span>Total Order Quantity</span><strong>${integer(totalUnits)} units</strong> (${integer(totalPacks)} packs)</div>
      <div><span>Total PO Investment</span><strong class="text-success">${money(totalCost)}</strong></div>
      <div><span>Retail Value</span><strong>${money(totalRetail)}</strong></div>`;
  }

  const elUnits = $('#poTotalUnits');
  if (elUnits) elUnits.textContent = `${integer(totalUnits)} units`;
  const elCost = $('#poTotalCost');
  if (elCost) elCost.textContent = money(totalCost);
}

function exportPoCsv() {
  const payload = state.payload;
  if (!payload) return;
  const vendor = $('#poVendorSelect')?.value || 'All-Suppliers';
  const items = getSelectedPoItems();

  const headers = ['PO Reference','Vendor','Product Code','Barcode','Product Description','Department','Pack Size','On Hand','Minimum Stock','Order Quantity','Unit Cost','Extended Cost','Unit Retail','Retail Opportunity'];
  const refNo = $('#poPrintRefNo').textContent || 'PO-DRAFT';

  const rows = items.map(r => [
    refNo,
    r.VendorName || vendor,
    r.ProductCode,
    r.Barcode,
    r.ProductName,
    r.Department,
    r.PurchaseByQty > 1 ? r.PurchaseByQty : 1,
    r.QOH,
    r.MinStock,
    r.OrderQty,
    r.UnitCost,
    r.LineCost,
    r.UnitRetail,
    r.LineRetail
  ]);

  const csv = [headers, ...rows].map(row => row.map(csvCell).join(',')).join('\r\n');
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([`\ufeff${csv}`], { type: 'text/csv;charset=utf-8' }));
  link.download = `Purchase-Order-${vendor.replace(/[^a-z0-9]/gi, '_')}-${new Date().toISOString().slice(0,10)}.csv`;
  link.click();
  URL.revokeObjectURL(link.href);
}

// 6. Dead Stock View
function renderDeadStock() {
  const payload = state.payload;
  if (!payload) return;
  const search = $('#deadstockSearch').value.trim().toLowerCase();
  const dept = $('#deadstockDepartment').value;

  const rows = (payload.DeadStock || []).filter(p => {
    if (dept && p.Department !== dept) return false;
    if (search && !String(p.ProductCode).includes(search) && !p.ProductName.toLowerCase().includes(search) && !p.Barcode.toLowerCase().includes(search)) return false;
    return true;
  });

  const totCost = rows.reduce((s, r) => s + r.CostValue, 0);
  const totRetail = rows.reduce((s, r) => s + r.RetailValue, 0);
  const totUnits = rows.reduce((s, r) => s + r.QOH, 0);

  $('#deadstockSummary').innerHTML = `
    <div><span>Dead Stock SKUs</span><strong>${integer(rows.length)}</strong></div>
    <div><span>Units Dormant</span><strong>${integer(totUnits)}</strong></div>
    <div><span>Capital Tied Up</span><strong class="text-danger">${money(totCost)}</strong></div>
    <div><span>Retail Value</span><strong>${money(totRetail)}</strong></div>`;

  sortAndPaginate(rows, 'deadstock', '#deadstockTable', '#deadstockPagination', row => {
    return `<tr>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td>${escapeHtml(row.Department)}</td>
      <td>${escapeHtml(row.Barcode || '—')}</td>
      <td class="number">${integer(row.QOH)}</td>
      <td class="number">${money(row.UnitCost)}</td>
      <td class="number">${money(row.UnitRetail)}</td>
      <td class="number text-danger"><strong>${money(row.CostValue)}</strong></td>
      <td class="number">${money(row.RetailValue)}</td>
    </tr>`;
  });
}

// 7. Exceptions View
function renderExceptions() {
  const payload = state.payload;
  if (!payload) return;
  const negative = state.exception === 'negative';
  const source = negative ? payload.NegativeStock : payload.Stockout;
  const search = $('#exceptionSearch').value.trim().toLowerCase();
  const dept = $('#exceptionDepartment').value;

  $('#negativeCount').textContent = integer((payload.NegativeStock || []).length);
  $('#stockoutCount').textContent = integer((payload.Stockout || []).length);
  $('#exceptionTitle').textContent = negative ? 'Negative stock reconciliation queue' : 'Stock-out availability queue';

  const rows = (source || []).filter(p => {
    if (dept && p.Department !== dept) return false;
    if (search && !String(p.ProductCode).includes(search) && !p.ProductName.toLowerCase().includes(search)) return false;
    return true;
  });

  const deficit = negative ? -rows.reduce((s, r) => s + r.QOH, 0) : 0;
  $('#exceptionCallout').innerHTML = negative
    ? `<strong>${integer(deficit)} units require reconciliation.</strong> Audit unposted vendor bills, pos return timing, and physical counts. This dashboard never modifies database records.`
    : `<strong>${integer(rows.length)} products currently have 0 on-hand stock.</strong> Prioritize active fast movers and Class A essentials.`;

  sortAndPaginate(rows, 'exceptions', '#exceptionTable', '#exceptionPagination', row => {
    const impact = negative ? Math.abs(row.CostValue) : row.SuggestedRetailValue;
    return `<tr>
      <td>${abcBadge(row.AbcClass)}</td>
      <td>${escapeHtml(row.ProductCode)}</td>
      <td><strong>${escapeHtml(row.ProductName)}</strong></td>
      <td>${escapeHtml(row.Department)}</td>
      <td class="number ${negative ? 'text-danger' : ''}">${integer(row.QOH)}</td>
      <td class="number">${integer(row.UnitsSold30)}</td>
      <td class="number">${money(row.UnitCost)}</td>
      <td class="number">${money(row.UnitRetail)}</td>
       <td class="number"><strong>${money(impact)}</strong></td>
       <td>${escapeHtml(String(row.OperationalClassification || 'ACTIVE').replaceAll('_', ' '))}</td>
       <td>${escapeHtml(row.ExceptionOwner || '—')}</td>
       <td>${row.ExceptionDueDate ? new Date(row.ExceptionDueDate).toLocaleDateString() : '—'}</td>
       <td><button class="button secondary governance-btn" data-code="${escapeHtml(row.ProductCode)}">Manage</button></td>
     </tr>`;
  });
}

// 8. Cycle Count Audit Sheet Generator
function renderCycleCountSheet() {
  const payload = state.payload;
  if (!payload) return;
  const dept = $('#countDepartment').value;
  const focus = $('#countFocus').value;
  const blindMode = $('#countBlindMode').checked;

  let items = payload.Products || [];
  if (dept) items = items.filter(p => p.Department === dept);

  if (focus === 'negative') items = items.filter(p => p.QOH < 0);
  else if (focus === 'classA') items = items.filter(p => p.AbcClass === 'A');
  else if (focus === 'deadstock') items = items.filter(p => p.QOH > 0 && p.UnitsSold90 === 0);
  else if (focus === 'reorder') items = items.filter(p => p.QOH >= 0 && p.MinStock > 0 && p.QOH <= p.MinStock);

  $('#printDeptName').textContent = dept || 'All Departments';
  $('#printDate').textContent = new Date().toLocaleDateString('en-US', { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
  $('#countSystemQohHeader').hidden = blindMode;

  const tbody = $('#countSheetTable tbody');
  // A 17k-row sheet is neither printable nor responsive: cap the rendered rows and say so
  // instead of freezing the view on every refresh.
  const maxRows = 500;
  const rendered = items.length > maxRows ? items.slice(0, maxRows) : items;
  const notice = $('#countSheetNotice');
  if (notice) {
    notice.hidden = items.length <= maxRows;
    notice.textContent = `Showing the first ${integer(maxRows)} of ${integer(items.length)} matching items. Narrow the department or focus queue to produce a complete printable sheet.`;
  }
  tbody.innerHTML = rendered.length ? rendered.map(item => `
    <tr>
      <td>${escapeHtml(item.ProductCode)}</td>
      <td>${escapeHtml(item.Barcode || '—')}</td>
      <td><strong>${escapeHtml(item.ProductName)}</strong></td>
      <td>${escapeHtml(item.Department)}</td>
      ${blindMode ? '' : `<td class="number">${integer(item.QOH)}</td>`}
      <td></td>
      <td></td>
      <td></td>
    </tr>
  `).join('') : '<tr><td colspan="8" class="empty-state">No items found for the selected department and focus queue.</td></tr>';
}

// View Switcher
const viewRenderers = {
  overview: () => {},
  sales: renderSales,
  departments: renderDepartments,
  replenishment: renderReplenishment,
  pobuilder: renderPoBuilder,
  deadstock: renderDeadStock,
  expiry: () => renderExpiryRisk(state.payload),
  exceptions: renderExceptions,
  cyclecount: renderCycleCountSheet
};

function renderActiveView() {
  const render = viewRenderers[state.view];
  if (render) render();
}

function switchView(view) {
  if (view !== 'departments') state.drilldown = null;
  state.view = view;
  $$('.nav-item').forEach(button => button.classList.toggle('active', button.dataset.view === view));
  $$('.view').forEach(section => section.classList.toggle('active', section.id === view));
  renderActiveView();
  const titles = {
    overview: 'Executive overview',
    sales: 'Sales & velocity',
    departments: 'Department performance',
    replenishment: 'Replenishment plan',
    pobuilder: 'Supplier purchase order generator',
    deadstock: 'Dead stock & stagnant capital',
    expiry: 'Expiry risk',
    exceptions: 'Inventory exceptions',
    cyclecount: 'Cycle count sheet'
  };
  $('#pageTitle').textContent = titles[view] || 'Inventory Dashboard';
  window.scrollTo({ top: 0, behavior: 'smooth' });
}

// CSV Exporter
function csvCell(value) {
  const text = String(value ?? '');
  return /[",\n]/.test(text) ? `"${text.replaceAll('"', '""')}"` : text;
}

function exportCurrentView() {
  const payload = state.payload;
  if (!payload) return;
  let name, headers, rows;

  if (state.view === 'sales') {
    name = 'sales-velocity';
    headers = ['ABC','Status','Code','Product','Department','Barcode','QOH','30d Sold','30d Revenue','30d Profit','Daily Velocity','Days Cover','Unit Cost','Unit Retail','Cost Value'];
    rows = (payload.Products || []).map(r => [r.AbcClass, r.VelocityStatus, r.ProductCode, r.ProductName, r.Department, r.Barcode, r.QOH, r.UnitsSold30, r.Revenue30, r.GrossProfit30, r.DailyVelocity, r.DaysOfCover ?? '', r.UnitCost, r.UnitRetail, r.CostValue]);
  } else if (state.view === 'pobuilder') {
    exportPoCsv();
    return;
  } else if (state.view === 'deadstock') {
    name = 'dead-stock';
    headers = ['Code','Product','Department','Barcode','QOH','Unit Cost','Unit Retail','Capital Tied Up','Retail Value'];
    rows = (payload.DeadStock || []).map(r => [r.ProductCode, r.ProductName, r.Department, r.Barcode, r.QOH, r.UnitCost, r.UnitRetail, r.CostValue, r.RetailValue]);
  } else if (state.view === 'expiry') {
    name = 'expiry-risk';
    headers = ['Risk','Code','Product','Department','Supplier','Expiry Date','Days Left','On Hand','30d Sold','Sell Through','Estimated Sell Through Days','Action Status','Action Owner','Action Due Date','Action Notes','Capital At Risk'];
    rows = getFilteredExpiryRows(payload).map(r => [r.RiskBand, r.ProductCode, r.ProductName, r.Department, r.VendorName, r.ExpiryDate, r.DaysToExpiry, r.QuantityOnHand, r.UnitsSold30, r.SellThroughStatus, r.EstimatedSellThroughDays ?? '', r.ActionStatus, r.ActionOwner, r.ActionDueDate ?? '', r.ActionNotes, r.CostValue]);
  } else if (state.view === 'replenishment') {
    name = 'replenishment-plan';
    headers = ['ABC','Code','Product','Department','Vendor','QOH','Min Stock','Daily Velocity','Days Cover','Order Qty','Order Cost','Retail Opportunity'];
    rows = (payload.Reorder || []).map(r => [r.AbcClass, r.ProductCode, r.ProductName, r.Department, r.VendorName, r.QOH, r.MinStock, r.DailyVelocity, r.DaysOfCover ?? '', r.SuggestedOrderQty, r.SuggestedOrderCost, r.SuggestedRetailValue]);
  } else if (state.view === 'departments' && state.drilldown) {
    name = `${state.drilldown}-items`;
    headers = ['ABC','Status','Code','Product','QOH','Min Stock','Daily Sold','Days Cover','Unit Cost','Unit Retail','Cost Value','30d Sales'];
    rows = (payload.Products || []).filter(p => p.Department === state.drilldown).map(r => [r.AbcClass, r.Status, r.ProductCode, r.ProductName, r.QOH, r.MinStock, r.DailyVelocity, r.DaysOfCover ?? '', r.UnitCost, r.UnitRetail, r.CostValue, r.Revenue30]);
  } else if (state.view === 'departments' || state.view === 'overview') {
    name = 'departments-summary';
    headers = ['Department','Products','Units','Cost Value','Retail Value','Potential Margin','30d Sales','30d Profit','Exceptions'];
    rows = (payload.Departments || []).map(d => [d.Department, d.Products, d.UnitsOnHand, d.CostValue, d.RetailValue, d.GrossMargin, d.SalesRevenue30, d.SalesProfit30, (d.NegativeItems + d.StockoutItems)]);
  } else {
    name = state.exception === 'negative' ? 'negative-stock' : 'stockouts';
    headers = ['ABC','Code','Product','Department','QOH','30d Sold','Unit Cost','Unit Retail','Impact Value'];
    const src = state.exception === 'negative' ? payload.NegativeStock : payload.Stockout;
    rows = (src || []).map(r => [r.AbcClass, r.ProductCode, r.ProductName, r.Department, r.QOH, r.UnitsSold30, r.UnitCost, r.UnitRetail, r.CostValue]);
  }

  const csv = [headers, ...rows].map(row => row.map(csvCell).join(',')).join('\r\n');
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([`\ufeff${csv}`], { type: 'text/csv;charset=utf-8' }));
  link.download = `${name}-${new Date().toISOString().slice(0,10)}.csv`;
  link.click();
  URL.revokeObjectURL(link.href);
}

// Global Event Listeners
document.addEventListener('click', event => {
  // 1. Navigation
  const nav = event.target.closest('[data-view]');
  if (nav) {
    switchView(nav.dataset.view);
  }
  const jump = event.target.closest('[data-go-view]');
  if (jump) switchView(jump.dataset.goView);

  // 2. Department link drilldown
  const dept = event.target.closest('[data-dept]');
  if (dept) {
    state.drilldown = dept.dataset.dept;
    switchView('departments');
    renderDepartments();
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  // 3. Exception tabs
  const tab = event.target.closest('[data-exception]');
  if (tab) {
    state.exception = tab.dataset.exception;
    $$('.tab').forEach(item => item.classList.toggle('active', item === tab));
    renderExceptions();
  }

  // 4. Chart tabs
  const chartTab = event.target.closest('[data-chart]');
  if (chartTab) {
    state.chartMetric = chartTab.dataset.chart;
    $$('.chart-tab').forEach(item => item.classList.toggle('active', item === chartTab));
    renderDepartmentChart();
  }

  // Canonical table key normalizer
  function resolveTableKey(raw) {
    const map = {
      'department': 'departments',
      'departments': 'departments',
      'exception': 'exceptions',
      'exceptions': 'exceptions',
      'po': 'pobuilder',
      'pobuilder': 'pobuilder',
      'sales': 'sales',
      'reorder': 'reorder',
      'drilldown': 'drilldown',
      'deadstock': 'deadstock'
    };
    return map[raw] || raw;
  }

  // 5. Table Header Sorting
  const th = event.target.closest('th.sortable');
  if (th) {
    const table = th.closest('table');
    const rawKey = table.id.replace('Table', '').toLowerCase();
    const tableKey = resolveTableKey(rawKey);
    const sortField = th.dataset.sort;
    if (state.tables[tableKey] && sortField) {
      const cfg = state.tables[tableKey];
      if (cfg.sortCol === sortField) {
        cfg.sortDir = cfg.sortDir === 'asc' ? 'desc' : 'asc';
      } else {
        cfg.sortCol = sortField;
        cfg.sortDir = 'desc';
      }
      cfg.page = 1;
      if (tableKey === 'sales') renderSales();
      else if (tableKey === 'departments') renderDepartments();
      else if (tableKey === 'drilldown') renderDepartments();
      else if (tableKey === 'reorder') renderReplenishment();
      else if (tableKey === 'pobuilder') renderPoBuilder();
      else if (tableKey === 'deadstock') renderDeadStock();
      else if (tableKey === 'exceptions') renderExceptions();
    }
  }

  // 6. Pagination prev/next buttons
  const pageBtn = event.target.closest('.page-btn');
  if (pageBtn) {
    const rawKey = pageBtn.dataset.table;
    const tableKey = resolveTableKey(rawKey);
    if (state.tables[tableKey]) {
      if (pageBtn.classList.contains('prev')) state.tables[tableKey].page--;
      if (pageBtn.classList.contains('next')) state.tables[tableKey].page++;
      if (tableKey === 'sales') renderSales();
      else if (tableKey === 'departments' || tableKey === 'drilldown') renderDepartments();
      else if (tableKey === 'reorder') renderReplenishment();
      else if (tableKey === 'pobuilder') renderPoBuilder();
      else if (tableKey === 'deadstock') renderDeadStock();
      else if (tableKey === 'exceptions') renderExceptions();
    }
  }
});

// Interactive PO Quantity Change Listener (maintains input focus while updating line & summary totals)
document.addEventListener('input', event => {
  if (event.target.classList.contains('qty-input')) {
    const input = event.target;
    const code = Number(input.dataset.code);
    const val = input.value;
    const qty = Math.max(0, Number(val) || 0);
    state.poCustomQuantities[code] = qty;

    const tr = input.closest('tr');
    if (tr) {
      const unitCost = Number(input.dataset.unitCost || 0);
      const unitRetail = Number(input.dataset.unitRetail || 0);
      const lineCostTd = tr.querySelector('.po-line-cost');
      const lineRetailTd = tr.querySelector('.po-line-retail');
      if (lineCostTd) lineCostTd.innerHTML = `<strong>${money(qty * unitCost)}</strong>`;
      if (lineRetailTd) lineRetailTd.textContent = money(qty * unitRetail);
    }
    updatePoTotalsOnly();
  }
});

// Page size change handler
document.addEventListener('change', event => {
  if (event.target.classList.contains('page-select')) {
    const rawKey = event.target.dataset.table;
    const tableKey = resolveTableKey(rawKey);
    if (state.tables[tableKey]) {
      state.tables[tableKey].pageSize = event.target.value;
      state.tables[tableKey].page = 1;
      if (tableKey === 'sales') renderSales();
      else if (tableKey === 'departments' || tableKey === 'drilldown') renderDepartments();
      else if (tableKey === 'reorder') renderReplenishment();
      else if (tableKey === 'pobuilder') renderPoBuilder();
      else if (tableKey === 'deadstock') renderDeadStock();
      else if (tableKey === 'exceptions') renderExceptions();
    }
  }
});

// Filter events
for (const id of ['salesSearch', 'salesDepartment', 'salesAbc', 'salesCover']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.sales.page = 1; renderSales(); });
}
for (const id of ['reorderSearch', 'reorderDepartment', 'reorderAbc', 'reorderAction']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.reorder.page = 1; renderReplenishment(); });
  $('#' + id)?.addEventListener('change', () => { state.tables.reorder.page = 1; renderReplenishment(); });
}
for (const id of ['poVendorSelect', 'poDeptSelect', 'poSearch', 'poPackRounding', 'poSelectionView']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.pobuilder.page = 1; renderPoBuilder(); });
  $('#' + id)?.addEventListener('change', () => { state.tables.pobuilder.page = 1; renderPoBuilder(); });
}
$('#poVendorSelect')?.addEventListener('change', () => {
  state.poReference = null;
  state.poStatus = null;
  const status = $('#poLifecycleStatus');
  if (status) { status.className = 'po-lifecycle-status'; status.textContent = 'Select a supplier, then save a local draft.'; }
});
for (const id of ['deadstockSearch', 'deadstockDepartment']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.deadstock.page = 1; renderDeadStock(); });
}
for (const id of ['expirySearch', 'expiryDepartment', 'expiryRisk', 'expirySellThrough', 'expiryActionFilter']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.expiry.page = 1; renderExpiryRisk(state.payload); });
  $('#' + id)?.addEventListener('change', () => { state.tables.expiry.page = 1; renderExpiryRisk(state.payload); });
}
for (const id of ['exceptionSearch', 'exceptionDepartment']) {
  $('#' + id)?.addEventListener('input', () => { state.tables.exceptions.page = 1; renderExceptions(); });
}
$('#drilldownSearch')?.addEventListener('input', () => { state.tables.drilldown.page = 1; renderDepartments(); });
$('#drilldownBackBtn')?.addEventListener('click', () => { state.drilldown = null; $('#drilldownSearch').value = ''; renderDepartments(); });

for (const id of ['countDepartment', 'countFocus', 'countBlindMode']) {
  $('#' + id)?.addEventListener('change', renderCycleCountSheet);
}
$('#printCountSheetBtn')?.addEventListener('click', () => window.print());
$('#printPoBtn')?.addEventListener('click', () => window.print());
$('#exportPoCsvBtn')?.addEventListener('click', exportPoCsv);
$('#savePoDraftBtn')?.addEventListener('click', () => savePurchaseOrder('DRAFT'));
$('#approvePoBtn')?.addEventListener('click', () => savePurchaseOrder('APPROVED'));
document.addEventListener('change', event => {
  const checkbox = event.target.closest?.('.po-select');
  if (checkbox) {
    state.poSelectedItems[Number(checkbox.dataset.code)] = checkbox.checked;
    renderPoBuilder();
    return;
  }
  const select = event.target.closest?.('.po-status-select');
  if (!select) return;
  const reference = select.dataset.reference;
  send('update-po-status', { reference, status: select.value });
});

function setVisiblePoSelection(selected) {
  for (const item of getPoItems()) state.poSelectedItems[item.ProductCode] = selected;
  renderPoBuilder();
}

$('#poToggleSelectionBtn')?.addEventListener('click', () => {
  const items = getPoItems();
  const allSelected = items.length > 0 && items.every(item => item.Selected);
  setVisiblePoSelection(!allSelected);
});
$('#poSortSelectedBtn')?.addEventListener('click', () => {
  state.poSelectedFirst = !state.poSelectedFirst;
  state.tables.pobuilder.sortCol = state.poSelectedFirst ? 'SelectionOrder' : 'SuggestedOrderCost';
  state.tables.pobuilder.sortDir = state.poSelectedFirst ? 'asc' : 'desc';
  renderPoBuilder();
});

function savePurchaseOrder(status) {
  const payload = state.payload;
  const vendorName = $('#poVendorSelect')?.value || '';
  const vendorMeta = (payload?.Vendors || []).find(v => v.VendorName === vendorName);
  const items = getSelectedPoItems();
  const lifecycle = $('#poLifecycleStatus');
  if (!vendorName || !vendorMeta || vendorMeta.VendorID <= 0) {
    lifecycle.className = 'po-lifecycle-status failed';
    lifecycle.textContent = 'Select one configured supplier before saving or approving a purchase order.';
    return;
  }
  if (!items.length) {
    lifecycle.className = 'po-lifecycle-status failed';
    lifecycle.textContent = 'Add at least one positive-quantity line before saving the purchase order.';
    return;
  }
  lifecycle.className = 'po-lifecycle-status testing';
  lifecycle.textContent = status === 'APPROVED' ? 'Saving approved local PO…' : 'Saving local PO draft…';
  send(status === 'APPROVED' ? 'approve-po' : 'save-po-draft', {
    reference: state.poReference || '',
    vendorID: vendorMeta.VendorID,
    vendorName: vendorMeta.VendorName,
    vendorContact: vendorMeta.Contact || '',
    vendorPhone: vendorMeta.Phone || '',
    vendorEmail: vendorMeta.Email || '',
    currencyCode: payload.CurrencyCode || 'TTD',
    lines: items.map(item => ({
      productCode: item.ProductCode,
      productName: item.ProductName,
      barcode: item.Barcode || '',
      department: item.Department,
      packSize: item.PurchaseByQty > 1 ? item.PurchaseByQty : 1,
      quantityOnHand: item.QOH,
      orderQty: item.OrderQty,
      unitCost: item.UnitCost,
      lineCost: item.LineCost
    }))
  });
}

// Header Buttons
$('#refreshBtn').addEventListener('click', () => { setLoading(); send('refresh'); });
$('#exportBtn').addEventListener('click', exportCurrentView);
$('#settingsBtn').addEventListener('click', () => { send('get-settings'); send('get-diagnostics'); });
$('#closeSettingsBtn').addEventListener('click', closeSettings);
$('#cancelSettingsBtn').addEventListener('click', closeSettings);
$('#testConnectionBtn').addEventListener('click', testConnection);

// Settings Form Handlers
function targetFromInputs() {
  const integrated = authMode() === 'windows';
  return {
    server: $('#serverInput').value.trim(),
    database: $('#databaseInput').value.trim(),
    integratedSecurity: integrated,
    user: integrated ? '' : $('#userInput').value.trim(),
    password: integrated ? '' : $('#passwordInput').value
  };
}
function authMode() { return document.querySelector('input[name="auth"]:checked')?.value || 'sql'; }
function updateTargetSummary() {
  const server = $('#serverInput')?.value.trim();
  const database = $('#databaseInput')?.value.trim();
  $('#targetSummary').textContent = server && database ? `${server} / ${database}` : 'Not entered';
}
function validateSettingsFields() {
  const server = $('#serverInput').value.trim();
  const database = $('#databaseInput').value.trim();
  const integrated = authMode() === 'windows';
  const user = $('#userInput').value.trim();
  const validServer = server.length > 0 && server.length <= 256;
  const validDatabase = database.length > 0 && database.length <= 128;
  const validUser = integrated || (user.length > 0 && user.length <= 128);
  $('#serverInput').setAttribute('aria-invalid', String(!validServer));
  $('#databaseInput').setAttribute('aria-invalid', String(!validDatabase));
  $('#userInput').setAttribute('aria-invalid', String(!validUser));
  if (!validServer || !validDatabase) {
    $('#connectionTestStatus').className = 'test-status failed';
    $('#connectionTestStatus').textContent = 'Enter both a valid SQL Server and database name.';
    return false;
  }
  if (!validUser) {
    $('#connectionTestStatus').className = 'test-status failed';
    $('#connectionTestStatus').textContent = 'Enter a SQL login user name, or choose Windows integrated security.';
    return false;
  }
  return true;
}
function setAuthMode(mode) {
  const option = document.querySelector(`input[name="auth"][value="${mode}"]`);
  if (option) option.checked = true;
  $('#sqlAuthFields').hidden = mode !== 'sql';
  if (mode === 'windows') $('#passwordInput').value = '';
  updateAuthenticationSummary();
  resetConnectionTest();
}
function updateAuthenticationSummary() {
  $('#authenticationText').textContent = authMode() === 'windows'
    ? 'Windows integrated security'
    : ($('#userInput').value.trim() ? `SQL account: ${$('#userInput').value.trim()}` : 'SQL Server account');
}
function authModeChanged() { setAuthMode(authMode()); updateAuthenticationSummary(); $('#userInput').focus(); }
function resetConnectionTest() {
  state.testedTarget = null;
  $('#saveSettingsBtn').disabled = true;
  $('#connectionTestStatus').className = 'test-status';
  $('#connectionTestStatus').textContent = 'Test the connection before saving.';
}
function setConnectionBusy(busy) {
  $('#testConnectionBtn').disabled = busy;
  $('#saveSettingsBtn').disabled = busy || !state.testedTarget;
  $('#serverInput').disabled = busy;
  $('#databaseInput').disabled = busy;
  $('#userInput').disabled = busy;
  $('#passwordInput').disabled = busy;
  $$('input[name="auth"]').forEach(option => { option.disabled = busy; });
  if (busy) {
    $('#connectionTestStatus').className = 'test-status testing';
    $('#connectionTestStatus').textContent = 'Testing the database connection…';
  }
}
function closeSettings() { $('#settingsModal').hidden = true; setConnectionBusy(false); resetConnectionTest(); }
function openSettingsModal() { $('#settingsModal').hidden = false; updateTargetSummary(); $('#serverInput').focus(); }

function openGovernance(productCode) {
  const product = (state.payload?.Products || []).find(row => String(row.ProductCode) === String(productCode));
  if (!product) return;
  state.pendingGovernanceCode = product.ProductCode;
  $('#governanceProductCode').value = product.ProductCode;
  $('#governanceProductLabel').textContent = `${product.ProductCode} — ${product.ProductName}`;
  $('#governanceClassification').value = product.OperationalClassification || 'ACTIVE';
  $('#governanceOwner').value = product.ExceptionOwner || '';
  $('#governanceReason').value = product.ExceptionReason || '';
  $('#governanceDueDate').value = product.ExceptionDueDate ? new Date(product.ExceptionDueDate).toISOString().slice(0, 10) : '';
  $('#governanceNotes').value = product.ExceptionNotes || '';
  $('#governanceStatus').className = 'test-status';
  $('#governanceStatus').textContent = 'Saved locally on this workstation only.';
  $('#governanceModal').hidden = false;
  $('#governanceClassification').focus();
}
function closeGovernance() { $('#governanceModal').hidden = true; state.pendingGovernanceCode = null; }

function openExpiryAction(recordID) {
  const row = (state.payload?.ExpiryRisks || []).find(item => Number(item.RecordID) === Number(recordID));
  if (!row) return;
  $('#expiryActionRecordID').value = row.RecordID;
  $('#expiryActionLabel').textContent = `${row.ProductCode} — ${row.ProductName} • expires ${new Date(row.ExpiryDate).toLocaleDateString()} • ${money(row.CostValue)} at cost`;
  $('#expiryActionStatus').value = row.ActionStatus || 'OPEN';
  $('#expiryActionOwner').value = row.ActionOwner || '';
  $('#expiryActionDueDate').value = row.ActionDueDate ? new Date(row.ActionDueDate).toISOString().slice(0, 10) : '';
  $('#expiryActionNotes').value = row.ActionNotes || '';
  $('#expiryActionStatusMessage').className = 'test-status';
  $('#expiryActionStatusMessage').textContent = 'Saved locally on this workstation only.';
  $('#expiryActionModal').hidden = false;
  $('#expiryActionStatus').focus();
}
function closeExpiryAction() { $('#expiryActionModal').hidden = true; }

document.addEventListener('click', event => {
  const button = event.target.closest?.('.governance-btn');
  if (button) openGovernance(button.dataset.code);
  const expiryButton = event.target.closest?.('.expiry-action-btn');
  if (expiryButton) openExpiryAction(expiryButton.dataset.recordId);
});
$('#closeGovernanceBtn')?.addEventListener('click', closeGovernance);
$('#cancelGovernanceBtn')?.addEventListener('click', closeGovernance);
$('#governanceModal')?.addEventListener('click', event => {
  if (event.target === $('#governanceModal')) closeGovernance();
});
$('#governanceForm')?.addEventListener('submit', event => {
  event.preventDefault();
  const code = Number($('#governanceProductCode').value);
  if (!code) return;
  $('#saveGovernanceBtn').disabled = true;
  $('#governanceStatus').className = 'test-status testing';
  $('#governanceStatus').textContent = 'Saving local annotation…';
  send('save-governance', {
    productCode: code,
    classification: $('#governanceClassification').value,
    owner: $('#governanceOwner').value,
    reasonCode: $('#governanceReason').value,
    dueDate: $('#governanceDueDate').value || null,
    notes: $('#governanceNotes').value
  });
  setTimeout(() => { $('#saveGovernanceBtn').disabled = false; }, 1000);
});
$('#closeExpiryActionBtn')?.addEventListener('click', closeExpiryAction);
$('#cancelExpiryActionBtn')?.addEventListener('click', closeExpiryAction);
$('#expiryActionModal')?.addEventListener('click', event => { if (event.target === $('#expiryActionModal')) closeExpiryAction(); });
$('#expiryActionForm')?.addEventListener('submit', event => {
  event.preventDefault();
  const recordID = Number($('#expiryActionRecordID').value);
  if (!recordID) return;
  $('#expiryActionStatusMessage').className = 'test-status testing';
  $('#expiryActionStatusMessage').textContent = 'Saving local expiry action…';
  send('save-expiry-action', {
    recordID,
    status: $('#expiryActionStatus').value,
    owner: $('#expiryActionOwner').value,
    dueDate: $('#expiryActionDueDate').value || null,
    notes: $('#expiryActionNotes').value
  });
});

function testConnection() {
  if (!validateSettingsFields()) return;
  const target = targetFromInputs();
  setConnectionBusy(true);
  send('test-settings', target);
}

$('#settingsForm').addEventListener('submit', event => {
  event.preventDefault();
  const target = targetFromInputs();
  if (!state.testedTarget || JSON.stringify(target) !== JSON.stringify(state.testedTarget)) {
    resetConnectionTest();
    testConnection();
    return;
  }
  setConnectionBusy(true);
  $('#connectionTestStatus').textContent = 'Verifying and saving the connection…';
  send('save-settings', target);
});

for (const input of [$('#serverInput'), $('#databaseInput'), $('#userInput'), $('#passwordInput')]) {
  input.addEventListener('input', () => { resetConnectionTest(); updateTargetSummary(); updateAuthenticationSummary(); });
}
for (const option of $$('input[name="auth"]')) {
  option.addEventListener('change', authModeChanged);
}
$('#settingsModal').addEventListener('click', event => {
  if (event.target === $('#settingsModal')) closeSettings();
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && !$('#settingsModal').hidden) closeSettings();
});

// Initialization
setLoading('Connecting to inventory & sales data…');
if (window.chrome?.webview?.postMessage) {
  send('load');
} else {
  loadDataFile();
}
