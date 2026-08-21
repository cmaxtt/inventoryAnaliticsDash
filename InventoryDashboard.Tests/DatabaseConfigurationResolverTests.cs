using InventoryDashboard;
using InventoryDashboard.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace InventoryDashboard.Tests;

/// <summary>Configurable fake connection tester for resolver tests.</summary>
internal sealed class FakeConnectionTester : IDatabaseConnectionTester
{
    private readonly Func<DatabaseSettings, DatabaseConnectionTestResult> _handler;

    public FakeConnectionTester(Func<DatabaseSettings, DatabaseConnectionTestResult> handler)
        => _handler = handler;

    public Task<DatabaseConnectionTestResult> TestAsync(DatabaseSettings settings, CancellationToken cancellationToken = default)
        => Task.FromResult(_handler(settings));

    public Task<DatabaseConnectionTestResult> TestAsync(DatabaseSettings settings, int connectTimeoutSeconds, CancellationToken cancellationToken = default)
        => Task.FromResult(_handler(settings));
}

/// <summary>Configurable fake registry provider for resolver tests.</summary>
internal sealed class FakeRegistryProvider : IRegistryDatabaseSettingsProvider
{
    private readonly DatabaseSettingsLoadResult _result;

    public FakeRegistryProvider(DatabaseSettingsLoadResult result)
        => _result = result;

    public DatabaseSettingsLoadResult TryLoad() => _result;
}

public class DatabaseConfigurationResolverTests
{
    private static readonly DatabaseSettings RegistrySettings = new()
    {
        Server = "REGSRV",
        Database = "REGDB",
        UserName = "reg_user",
        Password = "reg_pass",
        AuthenticationMode = DatabaseAuthenticationMode.SqlServer
    };

    private static AppConfig ConfigWithJson(bool valid = true)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var json = valid
            ? """{"Connection":{"Server":"JSONSRV","Database":"JSONDB","IntegratedSecurity":false,"User":"json_user","Password":"json_pass"}}"""
            : """{"Connection":{"Server":"","Database":""}}""";
        File.WriteAllText(path, json);
        return AppConfig.Load(path);
    }

    private static AppConfig ConfigWithoutFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"no-cfg-{Guid.NewGuid():N}.json");
        return AppConfig.Load(path);
    }

    [Fact]
    public async Task ValidJson_WithWorkingConnection_IsUsed()
    {
        var resolver = new DatabaseConfigurationResolver(
            ConfigWithJson(),
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Ready, RegistrySettings)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Ok("ok", "JSONSRV", "JSONDB", 12)),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.Json, result.Source);
        Assert.False(result.RequiresConfigurationUi);
        Assert.Equal("JSONSRV", result.Settings!.Server);
    }

    [Fact]
    public async Task NoJson_ValidRegistryConnection_IsUsedAndPersisted()
    {
        var config = ConfigWithoutFile();
        var resolver = new DatabaseConfigurationResolver(
            config,
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Ready, RegistrySettings)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Ok("ok", "REGSRV", "REGDB", 12)),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.Registry, result.Source);
        Assert.False(result.RequiresConfigurationUi);
        Assert.Equal("REGSRV", result.Settings!.Server);

        // Registry settings should have been persisted into the app's JSON config file.
        Assert.True(config.ConfigFileExists);
        var reloaded = AppConfig.Load(config.ConfigPath);
        Assert.Equal("REGSRV", reloaded.Connection.Server);
        Assert.Equal("REGDB", reloaded.Connection.Database);
        Assert.Equal("reg_user", reloaded.Connection.User);
    }

    [Fact]
    public async Task JsonConnectionFails_ValidRegistryConnection_FallsBackToRegistry()
    {
        var resolver = new DatabaseConfigurationResolver(
            ConfigWithJson(),
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Ready, RegistrySettings)),
            new FakeConnectionTester(settings =>
                settings.Server == "JSONSRV"
                    ? DatabaseConnectionTestResult.Failed("Login failed.")
                    : DatabaseConnectionTestResult.Ok("ok", "REGSRV", "REGDB", 12)),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.Registry, result.Source);
        Assert.Equal("REGSRV", result.Settings!.Server);
    }

    [Fact]
    public async Task JsonIsStructurallyValid_ButUnreachable_AndNoRegistry_KeepsJsonWithoutUi()
    {
        // A transient outage on a structurally valid JSON file must NOT hijack the settings
        // screen; the dashboard error banner already surfaces the failure.
        var resolver = new DatabaseConfigurationResolver(
            ConfigWithJson(),
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.NotConfigured, null)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Failed("server unreachable")),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.Json, result.Source);
        Assert.False(result.RequiresConfigurationUi);
    }

    [Fact]
    public async Task InvalidJson_NoRegistry_RequiresConfigurationUi()
    {
        var resolver = new DatabaseConfigurationResolver(
            ConfigWithJson(valid: false),
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.NotConfigured, null)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Failed("never called")),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.None, result.Source);
        Assert.True(result.RequiresConfigurationUi);
    }

    [Fact]
    public async Task NoJson_InvalidRegistry_RequiresConfigurationUi()
    {
        var resolver = new DatabaseConfigurationResolver(
            ConfigWithoutFile(),
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Failed("never called")),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.True(result.RequiresConfigurationUi);
        Assert.Equal(DatabaseConfigurationSource.None, result.Source);
    }

    [Fact]
    public async Task ValidJson_RegistryAlsoValid_JsonTakesPrecedence_AndConfigNotOverwritten()
    {
        var config = ConfigWithJson();
        var resolver = new DatabaseConfigurationResolver(
            config,
            new FakeRegistryProvider(new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Ready, RegistrySettings)),
            new FakeConnectionTester(_ => DatabaseConnectionTestResult.Ok("ok", "JSONSRV", "JSONDB", 12)),
            NullLogger<DatabaseConfigurationResolver>.Instance);

        var result = await resolver.ResolveAsync();

        Assert.Equal(DatabaseConfigurationSource.Json, result.Source);
        var reloaded = AppConfig.Load(config.ConfigPath);
        Assert.Equal("JSONSRV", reloaded.Connection.Server);
        Assert.Equal("json_user", reloaded.Connection.User);
    }
}
