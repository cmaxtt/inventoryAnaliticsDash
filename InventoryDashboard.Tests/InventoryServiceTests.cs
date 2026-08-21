using InventoryDashboard.Domain;
using Microsoft.Extensions.Logging.Abstractions;

namespace InventoryDashboard.Tests;

public sealed class InventoryServiceTests
{
    [Fact]
    public async Task TestConnection_BlankPasswordUsesStoredCredentialForChangedTarget()
    {
        var configPath = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var snapshotPath = Path.Combine(Path.GetTempPath(), $"snapshots-{Guid.NewGuid():N}.json");
        var governancePath = Path.Combine(Path.GetTempPath(), $"governance-{Guid.NewGuid():N}.json");
        var purchaseOrderPath = Path.Combine(Path.GetTempPath(), $"purchase-orders-{Guid.NewGuid():N}.json");
        var expiryActionPath = Path.Combine(Path.GetTempPath(), $"expiry-actions-{Guid.NewGuid():N}.json");
        var previousEnvironmentPassword = Environment.GetEnvironmentVariable("INVENTORY_DB_PASSWORD");
        Environment.SetEnvironmentVariable("INVENTORY_DB_PASSWORD", null);
        try
        {
            File.WriteAllText(configPath, """
                {
                  "Connection": {
                    "Server": "OLDSERVER",
                    "Database": "OLDDB",
                    "IntegratedSecurity": false,
                    "User": "inv_ro",
                    "Password": "stored-password"
                  }
                }
                """);
            var config = AppConfig.Load(configPath);
            var tester = new CapturingConnectionTester();
            var service = new InventoryService(
                config,
                tester,
                new LocalInventorySnapshotStore(snapshotPath),
                new LocalInventoryGovernanceStore(governancePath),
                new LocalPurchaseOrderStore(purchaseOrderPath),
                new LocalExpiryActionStore(expiryActionPath),
                NullLogger<InventoryService>.Instance);

            var result = await service.TestConnectionAsync(new ConnectionSettingsInput
            {
                Server = "NEWSERVER",
                Database = "NEWDB",
                IntegratedSecurity = false,
                User = "inv_ro",
                Password = ""
            });

            Assert.True(result.Success);
            Assert.NotNull(tester.Settings);
            Assert.Equal("NEWSERVER", tester.Settings!.Server);
            Assert.Equal("NEWDB", tester.Settings.Database);
            Assert.Equal("stored-password", tester.Settings.Password);

            config.SaveConnection(new ConnectionSettingsInput
            {
                Server = "NEWSERVER",
                Database = "NEWDB",
                IntegratedSecurity = false,
                User = "inv_ro",
                Password = ""
            });
            var reloaded = AppConfig.Load(configPath);
            Assert.Equal("NEWSERVER", reloaded.Connection.Server);
            Assert.Equal("NEWDB", reloaded.Connection.Database);
            Assert.Equal("stored-password", reloaded.Connection.Password);
        }
        finally
        {
            Environment.SetEnvironmentVariable("INVENTORY_DB_PASSWORD", previousEnvironmentPassword);
            foreach (var path in new[] { configPath, snapshotPath, governancePath, purchaseOrderPath, expiryActionPath })
                if (File.Exists(path)) File.Delete(path);
        }
    }

    private sealed class CapturingConnectionTester : IDatabaseConnectionTester
    {
        public DatabaseSettings? Settings { get; private set; }

        public Task<DatabaseConnectionTestResult> TestAsync(
            DatabaseSettings settings, CancellationToken cancellationToken = default)
        {
            Settings = settings;
            return Task.FromResult(DatabaseConnectionTestResult.Ok("ok", settings.Server, settings.Database, 1));
        }

        public Task<DatabaseConnectionTestResult> TestAsync(
            DatabaseSettings settings, int connectTimeoutSeconds, CancellationToken cancellationToken = default)
            => TestAsync(settings, cancellationToken);
    }
}
