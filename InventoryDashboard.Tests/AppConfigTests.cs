using InventoryDashboard;

namespace InventoryDashboard.Tests;

public class AppConfigTests
{
    [Fact]
    public void BuildConnectionString_IntegratedSecurity_OmitsCredentials()
    {
        var config = new AppConfig();
        config.Connection.IntegratedSecurity = true;
        config.Connection.User = "sa";
        config.Connection.Password = "secret";

        var cs = config.Connection.BuildConnectionString();

        Assert.Contains("Integrated Security=True", cs);
        Assert.DoesNotContain("Password=", cs);
        Assert.DoesNotContain("User ID=", cs);
    }

    [Fact]
    public void BuildConnectionString_UsesEnvironmentPasswordOverride()
    {
        const string key = "INVENTORY_DB_PASSWORD";
        var original = Environment.GetEnvironmentVariable(key);
        Environment.SetEnvironmentVariable(key, "env-secret-@123");
        try
        {
            var config = new AppConfig();
            config.Connection.IntegratedSecurity = false;
            config.Connection.User = "sa";
            config.Connection.Password = "disk-password";

            var cs = config.Connection.BuildConnectionString();

            Assert.Contains("env-secret-@123", cs);
            Assert.DoesNotContain("disk-password", cs);
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, original);
        }
    }

    [Theory]
    [InlineData(200, 120)] // clamped high
    [InlineData(1, 5)]     // clamped low
    [InlineData(30, 30)]   // in range
    public void BuildConnectionString_ClampsConnectTimeout(int configured, int expected)
    {
        var config = new AppConfig();
        config.Connection.CommandTimeoutSeconds = configured;

        var cs = config.Connection.BuildConnectionString();

        Assert.Contains($"Connect Timeout={expected}", cs);
    }

    [Fact]
    public void BuildConnectionString_IncludesApplicationName()
    {
        var cs = new AppConfig().Connection.BuildConnectionString();

        Assert.Contains("Application Name=InventoryDashboard", cs);
    }

    [Fact]
    public void Reporting_DefaultCurrencyIsTtd_ParkViewDrugsTrinidad()
    {
        // Park View Drugs is a Trinidad & Tobago store; monetary figures are TTD.
        // This pins the correct default so a regression can't silently flip it back to USD.
        Assert.Equal("TTD", new AppConfig().Reporting.CurrencyCode);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaultsWithPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"no-such-config-{Guid.NewGuid():N}.json");

        var config = AppConfig.Load(path);

        Assert.Equal("HPWIN11", config.Connection.Server);
        Assert.Equal("PVSQLDBN", config.Connection.Database);
        Assert.Equal(path, config.ConfigPath);
        Assert.Null(config.ConfigurationWarning);
    }

    [Fact]
    public void Load_InvalidJson_SetsWarning()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "{ this is not valid json ");
        try
        {
            var config = AppConfig.Load(path);

            Assert.NotNull(config.ConfigurationWarning);
            Assert.Contains("could not be read", config.ConfigurationWarning);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_ValidJson_ParsesFields()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """{"Connection":{"Server":"SRV","Database":"DBX","IntegratedSecurity":true},"Reporting":{"CurrencyCode":"ttd"}}""");
        try
        {
            var config = AppConfig.Load(path);

            Assert.Equal("SRV", config.Connection.Server);
            Assert.Equal("DBX", config.Connection.Database);
            Assert.True(config.Connection.IntegratedSecurity);
            Assert.Equal("ttd", config.Reporting.CurrencyCode); // raw, normalized later by CurrencyRules
            Assert.Null(config.ConfigurationWarning);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaveConnectionTarget_PersistsAndRoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var config = AppConfig.Load(path);

        config.SaveConnectionTarget("NEWSRV", "NEWDB");

        Assert.True(File.Exists(path));
        var reloaded = AppConfig.Load(path);
        Assert.Equal("NEWSRV", reloaded.Connection.Server);
        Assert.Equal("NEWDB", reloaded.Connection.Database);
        File.Delete(path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void SaveConnectionTarget_EmptyServer_Throws(string server)
    {
        var config = new AppConfig();

        Assert.Throws<ArgumentException>(() => config.SaveConnectionTarget(server, "DB"));
    }

    [Fact]
    public void SaveConnection_SqlCredentials_PersistAndRoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var config = AppConfig.Load(path);

        config.SaveConnection(new ConnectionSettingsInput
        {
            Server = "NEWSRV",
            Database = "NEWDB",
            IntegratedSecurity = false,
            User = "inv_ro",
            Password = "s3cret"
        });

        var reloaded = AppConfig.Load(path);
        Assert.False(reloaded.Connection.IntegratedSecurity);
        Assert.Equal("inv_ro", reloaded.Connection.User);
        Assert.Equal("s3cret", reloaded.Connection.Password);
        Assert.Contains("User ID=inv_ro", reloaded.Connection.BuildConnectionString());
        File.Delete(path);
    }

    [Fact]
    public void SaveConnection_IntegratedSecurity_ClearsCredentials()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var config = AppConfig.Load(path);
        config.Connection.User = "sa";
        config.Connection.Password = "old-password";

        config.SaveConnection(new ConnectionSettingsInput
        {
            Server = "NEWSRV",
            Database = "NEWDB",
            IntegratedSecurity = true
        });

        var reloaded = AppConfig.Load(path);
        Assert.True(reloaded.Connection.IntegratedSecurity);
        Assert.Equal("", reloaded.Connection.User);
        Assert.Equal("", reloaded.Connection.Password);
        Assert.DoesNotContain("Password=", reloaded.Connection.BuildConnectionString());
        File.Delete(path);
    }

    [Fact]
    public void SaveConnection_BlankPassword_KeepsStoredCredential()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}.json");
        var config = AppConfig.Load(path);
        config.Connection.User = "inv_ro";
        config.Connection.Password = "stored-password";

        config.SaveConnection(new ConnectionSettingsInput
        {
            Server = "NEWSRV",
            Database = "NEWDB",
            IntegratedSecurity = false,
            User = "inv_ro",
            Password = ""
        });

        var reloaded = AppConfig.Load(path);
        Assert.Equal("stored-password", reloaded.Connection.Password);
        File.Delete(path);
    }
}
