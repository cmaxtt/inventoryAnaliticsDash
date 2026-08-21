using InventoryDashboard.Domain;
using Microsoft.Extensions.Logging;

namespace InventoryDashboard;

/// <summary>Where the active database configuration came from.</summary>
public enum DatabaseConfigurationSource
{
    /// <summary>The application's JSON configuration file.</summary>
    Json,

    /// <summary>The legacy Techware registry fallback.</summary>
    Registry,

    /// <summary>No working configuration was found; the setup UI is required.</summary>
    None
}

/// <summary>Result of startup database-configuration resolution.</summary>
public sealed record DatabaseConfigurationResolutionResult(
    DatabaseConfigurationSource Source,
    DatabaseSettings? Settings,
    bool RequiresConfigurationUi)
{
    public static DatabaseConfigurationResolutionResult Resolved(DatabaseConfigurationSource source, DatabaseSettings settings)
        => new(source, settings, false);

    public static DatabaseConfigurationResolutionResult NeedsConfigurationUi()
        => new(DatabaseConfigurationSource.None, null, true);
}

/// <summary>Resolves the SQL Server configuration at startup: JSON first, then the legacy
/// Techware registry, then the configuration UI.</summary>
public interface IDatabaseConfigurationResolver
{
    Task<DatabaseConfigurationResolutionResult> ResolveAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Startup configuration resolution. Priority: existing valid JSON configuration, then the
/// legacy Techware registry fallback, then the configuration UI. A structurally valid JSON
/// configuration that merely fails its connection probe is kept (never overwritten by the
/// registry) so transient outages surface the normal dashboard error banner instead of
/// hijacking the settings screen; the registry can only supply settings when JSON is absent
/// or structurally unusable and the registry credentials actually connect.
/// </summary>
public sealed class DatabaseConfigurationResolver : IDatabaseConfigurationResolver
{
    private readonly AppConfig _config;
    private readonly IRegistryDatabaseSettingsProvider _registry;
    private readonly IDatabaseConnectionTester _connectionTester;
    private readonly ILogger<DatabaseConfigurationResolver> _logger;

    public DatabaseConfigurationResolver(
        AppConfig config,
        IRegistryDatabaseSettingsProvider registry,
        IDatabaseConnectionTester connectionTester,
        ILogger<DatabaseConfigurationResolver> logger)
    {
        _config = config;
        _registry = registry;
        _connectionTester = connectionTester;
        _logger = logger;
    }

    public async Task<DatabaseConfigurationResolutionResult> ResolveAsync(
        CancellationToken cancellationToken = default)
    {
        DatabaseSettings? jsonSettings = null;
        var jsonStructurallyValid = _config.ConfigFileExists && TryBuildFromConfig(out jsonSettings);

        if (jsonStructurallyValid && jsonSettings is not null)
        {
            _logger.LogInformation(
                "Database configuration JSON found. Testing connection to {Server}/{Database}.",
                jsonSettings.Server, jsonSettings.Database);
            var jsonTest = await _connectionTester.TestAsync(jsonSettings, cancellationToken);
            if (jsonTest.Success)
            {
                _logger.LogInformation("Existing database configuration is valid. Using it.");
                return DatabaseConfigurationResolutionResult.Resolved(DatabaseConfigurationSource.Json, jsonSettings);
            }

            _logger.LogWarning(
                "Existing database configuration could not connect: {Reason}. Attempting legacy Techware Registry configuration.",
                jsonTest.Message);
        }
        else
        {
            _logger.LogInformation(
                "Database configuration JSON not found or incomplete. Attempting legacy Techware Registry configuration.");
        }

        var registryLoad = _registry.TryLoad();
        if (registryLoad.Status == DatabaseSettingsLoadStatus.Ready && registryLoad.Settings is { } registrySettings)
        {
            _logger.LogInformation(
                "Legacy Registry configuration found for {Server}/{Database}.",
                registrySettings.Server, registrySettings.Database);
            _logger.LogInformation(
                registrySettings.AuthenticationMode == DatabaseAuthenticationMode.Windows
                    ? "Windows Authentication selected."
                    : "SQL Server Authentication selected.");
            _logger.LogInformation("Testing SQL Server connection.");

            var registryTest = await _connectionTester.TestAsync(registrySettings, cancellationToken);
            if (registryTest.Success)
            {
                _logger.LogInformation("Registry-based database connection succeeded. Persisting normalized configuration.");
                Persist(registrySettings);
                return DatabaseConfigurationResolutionResult.Resolved(DatabaseConfigurationSource.Registry, registrySettings);
            }

            _logger.LogWarning("Registry-based database connection failed: {Reason}.", registryTest.Message);
        }
        else if (registryLoad.Status == DatabaseSettingsLoadStatus.Invalid)
        {
            _logger.LogWarning("Legacy Registry configuration was found but is incomplete or invalid.");
        }

        // Keep a structurally valid JSON configuration even though its probe failed: the outage
        // may be transient and the dashboard error banner already handles that state. Only when
        // there is genuinely no usable configuration do we hand control to the setup UI.
        if (jsonStructurallyValid && jsonSettings is not null)
        {
            _logger.LogInformation("Keeping the existing database configuration; the setup screen will not be shown.");
            return DatabaseConfigurationResolutionResult.Resolved(DatabaseConfigurationSource.Json, jsonSettings);
        }

        _logger.LogInformation("Opening database configuration screen.");
        return DatabaseConfigurationResolutionResult.NeedsConfigurationUi();
    }

    private bool TryBuildFromConfig(out DatabaseSettings settings)
    {
        var connection = _config.Connection;
        var server = connection.Server?.Trim();
        var database = connection.Database?.Trim();
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database))
        {
            settings = null!;
            return false;
        }

        var mode = connection.IntegratedSecurity
            ? DatabaseAuthenticationMode.Windows
            : DatabaseAuthenticationMode.SqlServer;
        if (mode == DatabaseAuthenticationMode.SqlServer && string.IsNullOrWhiteSpace(connection.User))
        {
            settings = null!;
            return false;
        }

        settings = new DatabaseSettings
        {
            Server = server,
            Database = database,
            UserName = connection.User?.Trim() ?? string.Empty,
            Password = Environment.GetEnvironmentVariable("INVENTORY_DB_PASSWORD") ?? connection.Password ?? string.Empty,
            AuthenticationMode = mode
        };
        return true;
    }

    /// <summary>Persists registry-derived settings through the app's normal JSON save path so the
    /// registry remains a bootstrap source only. Failures are logged but never fatal at startup.</summary>
    private void Persist(DatabaseSettings settings)
    {
        try
        {
            _config.SaveConnection(new ConnectionSettingsInput
            {
                Server = settings.Server,
                Database = settings.Database,
                IntegratedSecurity = settings.AuthenticationMode == DatabaseAuthenticationMode.Windows,
                User = settings.UserName,
                Password = settings.Password
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Registry-based settings could not be persisted; continuing with in-memory configuration.");
        }
    }
}
