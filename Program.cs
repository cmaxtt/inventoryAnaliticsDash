using InventoryDashboard;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace InventoryDashboard;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Structured file logging under the per-user local app data folder. The sink
        // writes refresh duration, row counts, target, and full exceptions — never
        // credentials or customer/patient data. Logs are retained for 14 days.
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InventoryDashboard", "logs");
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(logDirectory, "dashboard-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        try
        {
            // A second instance would race the first one's local workpaper files
            // (%LOCALAPPDATA%\InventoryDashboard\*.json). Refuse to start instead of corrupting them.
            using var instance = new Mutex(initiallyOwned: true, @"Local\InventoryDashboard.SingleInstance", out var isFirst);
            if (!isFirst)
            {
                MessageBox.Show("The Inventory Analytics Dashboard is already running on this workstation.",
                    "Inventory Analytics Dashboard", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var builder = Host.CreateApplicationBuilder();
            builder.Services.AddSerilog(Log.Logger);

            builder.Services.AddSingleton(_ => AppConfig.Load());
            builder.Services.AddSingleton<IRegistryDatabaseSettingsProvider, RegistryDatabaseSettingsProvider>();
            builder.Services.AddSingleton<IDatabaseConnectionStringFactory, DatabaseConnectionStringFactory>();
            builder.Services.AddSingleton<IDatabaseConnectionTester, DatabaseConnectionTester>();
            builder.Services.AddSingleton<IDatabaseConfigurationResolver, DatabaseConfigurationResolver>();
            builder.Services.AddSingleton<IInventorySnapshotStore, LocalInventorySnapshotStore>();
            builder.Services.AddSingleton<IInventoryGovernanceStore, LocalInventoryGovernanceStore>();
            builder.Services.AddSingleton<IPurchaseOrderStore, LocalPurchaseOrderStore>();
            builder.Services.AddSingleton<IExpiryActionStore, LocalExpiryActionStore>();
            builder.Services.AddSingleton<InventoryService>();
            builder.Services.AddSingleton<MainForm>();

            using var host = builder.Build();

            ApplicationConfiguration.Initialize();
            Application.Run(host.Services.GetRequiredService<MainForm>());
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "InventoryDashboard terminated unexpectedly");
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }
}
