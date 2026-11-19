using System;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace InventoryDashboard;

public partial class MainForm : Form
{
    private readonly WebView2 _webView;
    private readonly AppConfig _config;
    private readonly InventoryService _service;
    private readonly IDatabaseConfigurationResolver _configResolver;
    private readonly ILogger<MainForm> _logger;
    private CancellationTokenSource? _refreshCts;
    private bool _requiresConfigurationUi;

    /// <summary>Per-user storage for the refresh payload. Never written into the install directory.</summary>
    private readonly string _payloadDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InventoryDashboard", "payload");
    private readonly string _webViewProfileDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InventoryDashboard", "webview2");
    private string _payloadPath => Path.Combine(_payloadDirectory, "data.json");

    public MainForm(
        AppConfig config,
        InventoryService service,
        IDatabaseConfigurationResolver configResolver,
        ILogger<MainForm> logger)
    {
        _config = config;
        _service = service;
        _configResolver = configResolver;
        _logger = logger;

        Text = "Inventory Analytics Dashboard";
        WindowState = FormWindowState.Maximized;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = System.Drawing.Color.FromArgb(6, 29, 59);

        _webView = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(_webView);

        _webView.CoreWebView2InitializationCompleted += OnCoreInit;
        Load += OnLoad;
    }

    private async void OnLoad(object? sender, EventArgs e)
    {
        // Resolve the database configuration before the frontend requests its first load so a
        // valid legacy Registry fallback (or persisted JSON) is in place by the time data loads.
        // A valid JSON file that merely fails its probe is never replaced; only an absent or
        // structurally unusable configuration hands control to the settings screen.
        try
        {
            var resolution = await _configResolver.ResolveAsync();
            _requiresConfigurationUi = resolution.RequiresConfigurationUi;
            if (_requiresConfigurationUi)
                _logger.LogInformation("No usable database configuration found; the settings screen will be shown.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Database configuration resolution failed; falling back to the settings screen.");
            _requiresConfigurationUi = true;
        }

        // The WebView2 Evergreen runtime is a separate install. Check it before initialisation so a
        // missing runtime produces an actionable message instead of an unhandled exception.
        try
        {
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The WebView2 Evergreen runtime is not installed.");
            MessageBox.Show(
                "The Microsoft Edge WebView2 Runtime is required but was not found on this workstation.\n\n" +
                "Install it from https://go.microsoft.com/fwlink/p/?LinkId=2124703 and start the dashboard again.",
                "Inventory Analytics Dashboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        try
        {
            Directory.CreateDirectory(_payloadDirectory);
            // Keep the browser profile in per-user storage too: WebView2's default profile folder
            // sits beside the executable, which is not writable under Program Files and would leave
            // cache data inside the installation.
            Directory.CreateDirectory(_webViewProfileDirectory);
            var environment = await CoreWebView2Environment.CreateAsync(null, _webViewProfileDirectory);
            await _webView.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "WebView2 could not be initialised.");
            MessageBox.Show("The embedded browser could not start: " + ex.Message,
                "Inventory Analytics Dashboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnCoreInit(object? sender, CoreWebView2InitializationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            var settings = _webView.CoreWebView2.Settings;
            settings.AreDefaultContextMenusEnabled = false;
            settings.IsStatusBarEnabled = false;
            // No developer tools: the page holds live cost/price data and the settings dialog is in
            // the same document tree, so the inspector must not be reachable from the keyboard.
            settings.AreDevToolsEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            _webView.CoreWebView2.WebMessageReceived += OnWebMessage;

            // The dashboard payload (multi-megabyte) is served from per-user storage rather than
            // written next to the executable, so a read-only or all-users install still works.
            // It needs its own reserved host because WebView2's virtual-host mapping handles the
            // request itself — a WebResourceRequested handler never sees those URLS.
            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "payload.local", _payloadDirectory, CoreWebView2HostResourceAccessKind.Allow);

            // Serve the embedded wwwroot via a reserved virtual host.
            var www = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "inventory.local", www, CoreWebView2HostResourceAccessKind.DenyCors);
            _webView.CoreWebView2.Navigate("https://inventory.local/index.html");
        }
        else
        {
            MessageBox.Show("WebView2 failed to initialize: " + e.InitializationException?.Message,
                "Inventory Analytics Dashboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Serves the refresh payload from <c>%LOCALAPPDATA%</c> on its own reserved host, so the
    /// dashboard can read it without writing anything into the install directory.</summary>
    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Frontend sends JSON: { "cmd": "load" } or { "cmd":"refresh" } via window.chrome.webview.postMessage(JSON.stringify(...)).
        // Use TryGetWebMessageAsString: the frontend posts a string, so WebMessageAsJson would return the string value,
        // not a parseable object with a "cmd" property.
        if (e.TryGetWebMessageAsString() is not string raw) return;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var cmd = root.TryGetProperty("cmd", out var c) ? c.GetString() : "";
            switch (cmd)
            {
                case "load":
                    if (_requiresConfigurationUi)
                    {
                        // First-run: no usable configuration yet. Open the settings screen with a
                        // clear prompt instead of attempting a doomed dashboard load.
                        PostHostMessage("open-settings", new { Prompt = "The application could not locate a valid database configuration. Please confirm the SQL Server settings." });
                        break;
                    }
                    _ = RefreshDashboardAsync();
                    break;
                case "refresh":
                    _ = RefreshDashboardAsync();
                    break;
                case "get-settings":
                    PostHostMessage("connection-settings", new ConnectionSettingsData
                    {
                        Server = _config.Connection.Server,
                        Database = _config.Connection.Database,
                        IntegratedSecurity = _config.Connection.IntegratedSecurity,
                        Username = _config.Connection.IntegratedSecurity ? "" : _config.Connection.User,
                        // The stored password is never sent to the page. Leaving the field blank means
                        // "keep the stored password" on both test and save.
                        Authentication = _config.Connection.IntegratedSecurity
                            ? "Windows integrated security"
                            : $"SQL account: {_config.Connection.User}"
                    });
                    break;
                case "get-diagnostics":
                    PostHostMessage("diagnostics", new
                    {
                        Version = typeof(MainForm).Assembly.GetName().Version?.ToString() ?? "unknown",
                        ConfigPath = string.IsNullOrWhiteSpace(_config.ConfigPath) ? "(none found)" : _config.ConfigPath,
                        LogDirectory = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "InventoryDashboard", "logs"),
                        PayloadPath = _payloadPath,
                        Server = _config.Connection.Server,
                        Database = _config.Connection.Database,
                        Authentication = _config.Connection.IntegratedSecurity
                            ? "Windows integrated security"
                            : $"SQL account: {_config.Connection.User}"
                    });
                    break;
                case "test-settings":
                case "save-settings":
                    var server = root.TryGetProperty("server", out var serverElement)
                        ? serverElement.GetString() ?? ""
                        : "";
                    var database = root.TryGetProperty("database", out var databaseElement)
                        ? databaseElement.GetString() ?? ""
                        : "";
                    var integratedSecurity = root.TryGetProperty("integratedSecurity", out var integratedElement)
                        && integratedElement.GetBoolean();
                    var user = root.TryGetProperty("user", out var userElement)
                        ? userElement.GetString() ?? ""
                        : "";
                    var password = root.TryGetProperty("password", out var passwordElement)
                        ? passwordElement.GetString() ?? ""
                        : "";
                    _ = TestOrSaveConnectionAsync(new ConnectionSettingsInput
                    {
                        Server = server,
                        Database = database,
                        IntegratedSecurity = integratedSecurity,
                        User = user,
                        Password = password
                    }, cmd == "save-settings");
                    break;
                case "save-governance":
                    var governance = JsonSerializer.Deserialize<GovernanceAnnotationInput>(
                        raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (governance is not null)
                        _ = SaveGovernanceAsync(governance);
                    break;
                case "save-expiry-action":
                    var expiryAction = JsonSerializer.Deserialize<ExpiryActionInput>(
                        raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (expiryAction is not null)
                        _ = SaveExpiryActionAsync(expiryAction);
                    break;
                case "save-po-draft":
                case "approve-po":
                    var purchaseOrder = JsonSerializer.Deserialize<PurchaseOrderDraftInput>(
                        raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (purchaseOrder is not null)
                        _ = SavePurchaseOrderAsync(purchaseOrder, cmd == "approve-po" ? "APPROVED" : "DRAFT");
                    break;
                case "update-po-status":
                    var purchaseOrderStatus = JsonSerializer.Deserialize<PurchaseOrderStatusInput>(
                        raw, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (purchaseOrderStatus is not null)
                        _ = UpdatePurchaseOrderStatusAsync(purchaseOrderStatus);
                    break;
            }
        }
        catch (Exception ex)
        {
            // A malformed or unrecognised message is a UI bug, not a crash: log it so the failure
            // leaves a trace instead of disappearing.
            _logger.LogWarning(ex, "Unreadable WebView message was ignored.");
        }
    }

    private async Task TestOrSaveConnectionAsync(ConnectionSettingsInput input, bool save)
    {
        var server = input.Server.Trim();
        var database = input.Database.Trim();
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database))
        {
            PostHostMessage(save ? "connection-save-result" : "connection-test-result", new ConnectionTestResult
            {
                Success = false,
                Server = server,
                Database = database,
                Error = "Server and database are required."
            });
            return;
        }
        if (!input.IntegratedSecurity && string.IsNullOrWhiteSpace(input.User))
        {
            PostHostMessage(save ? "connection-save-result" : "connection-test-result", new ConnectionTestResult
            {
                Success = false,
                Server = server,
                Database = database,
                Error = "Enter the SQL login user name, or choose Windows integrated security."
            });
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(
            Math.Clamp(_config.Connection.CommandTimeoutSeconds + 5, 10, 35)));
        ConnectionTestResult result;
        try
        {
            result = await _service.TestConnectionAsync(input, timeout.Token);
            if (save && result.Success)
                _config.SaveConnection(input);
        }
        catch (OperationCanceledException)
        {
            result = new ConnectionTestResult
            {
                Success = false,
                Server = server,
                Database = database,
                Error = "The connection test timed out. Check the server name, network, and SQL service."
            };
        }
        catch (Exception ex)
        {
            result = new ConnectionTestResult
            {
                Success = false,
                Server = server,
                Database = database,
                Error = save
                    ? $"The settings could not be saved: {ex.Message}"
                    : $"The connection test failed: {ex.Message}"
            };
        }

        PostHostMessage(save ? "connection-save-result" : "connection-test-result", result);
        if (save && result.Success)
        {
            _requiresConfigurationUi = false;
            await RefreshDashboardAsync();
        }
    }

    private async Task SaveGovernanceAsync(GovernanceAnnotationInput input)
    {
        try
        {
            await _service.SaveGovernanceAsync(input);
            PostHostMessage("governance-save-result", new { Success = true });
            await RefreshDashboardAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Local governance annotation could not be saved for product {ProductCode}.", input.ProductCode);
            PostHostMessage("governance-save-result", new { Success = false, Error = ex.Message });
        }
    }

    private async Task SaveExpiryActionAsync(ExpiryActionInput input)
    {
        try
        {
            await _service.SaveExpiryActionAsync(input);
            PostHostMessage("expiry-action-save-result", new { Success = true });
            await RefreshDashboardAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Local expiry action could not be saved for record {RecordID}.", input.RecordID);
            PostHostMessage("expiry-action-save-result", new { Success = false, Error = ex.Message });
        }
    }

    private async Task SavePurchaseOrderAsync(PurchaseOrderDraftInput input, string status)
    {
        try
        {
            var draft = await _service.SavePurchaseOrderAsync(input, status);
            PostHostMessage("po-save-result", new
            {
                Success = true,
                draft.Reference,
                draft.Status,
                draft.TotalUnits,
                draft.TotalCost
            });
            await RefreshDashboardAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Purchase order draft could not be saved.");
            PostHostMessage("po-save-result", new { Success = false, Error = ex.Message });
        }
    }

    private async Task UpdatePurchaseOrderStatusAsync(PurchaseOrderStatusInput input)
    {
        try
        {
            var draft = await _service.UpdatePurchaseOrderStatusAsync(input);
            PostHostMessage("po-status-result", new
            {
                Success = true,
                draft.Reference,
                draft.Status
            });
            await RefreshDashboardAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Purchase order status could not be updated for {Reference}.", input.Reference);
            PostHostMessage("po-status-result", new { Success = false, Error = ex.Message });
        }
    }

    private async Task RefreshDashboardAsync()
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _refreshCts = new CancellationTokenSource();

        try
        {
            var payload = await _service.LoadDashboardAsync(_refreshCts.Token);
            await PostPayloadAsync(payload);
        }
        catch (OperationCanceledException)
        {
            // A newer refresh request superseded this one.
        }
        catch (Exception ex)
        {
            // The service already logs DB failures; this catches transport/script failures
            // that would otherwise be swallowed by the fire-and-forget call and surfaces
            // them to the UI banner instead of leaving a stale "Live data" state.
            _logger.LogError(ex, "Failed to deliver the dashboard payload to the UI");
            PostHostMessage("dashboard-error", new { Message = ex.Message });
        }
    }

    /// <summary>
    /// Delivers the full dashboard payload to the frontend losslessly. WebView2 silently drops
    /// multi-MB messages on <c>PostWebMessageAsJson</c>, so the payload is written atomically to
    /// per-user storage and the frontend fetches it from the reserved <c>/payload/</c> origin
    /// (see <see cref="OnWebResourceRequested"/>). Small command/control messages (connection
    /// settings/test/save results) still use the web-message channel.
    /// </summary>
    private async Task PostPayloadAsync(DashboardPayload payload)
    {
        if (_webView?.CoreWebView2 == null) return;
        Directory.CreateDirectory(_payloadDirectory);
        var jsonPath = _payloadPath;
        var temporaryPath = jsonPath + ".tmp";
        await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(payload));
        File.Move(temporaryPath, jsonPath, true);
        await _webView.CoreWebView2.ExecuteScriptAsync("if (window.loadDataFile) window.loadDataFile();");
    }

    private void PostHostMessage(string type, object data)
    {
        if (_webView?.CoreWebView2 == null) return;
        var json = JsonSerializer.Serialize(new { Type = type, Data = data });
        _webView.CoreWebView2.PostWebMessageAsJson(json);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        _webView?.Dispose();
        base.OnFormClosing(e);
    }
}
