using InventoryDashboard.Domain;
using Microsoft.Data.SqlClient;

namespace InventoryDashboard.Tests;

public class DatabaseConnectionStringFactoryTests
{
    private static DatabaseSettings SqlSettings(string password = "s3cret")
        => new()
        {
            Server = "SRV1",
            Database = "DB1",
            UserName = "app_login",
            Password = password,
            AuthenticationMode = DatabaseAuthenticationMode.SqlServer
        };

    [Fact]
    public void WindowsAuth_GeneratesIntegratedSecurity_WithoutCredentials()
    {
        var settings = new DatabaseSettings
        {
            Server = "SRV1",
            Database = "DB1",
            UserName = "app_login",
            Password = "s3cret",
            AuthenticationMode = DatabaseAuthenticationMode.Windows
        };

        var parsed = new SqlConnectionStringBuilder(new DatabaseConnectionStringFactory().Create(settings));

        Assert.True(parsed.IntegratedSecurity);
        Assert.Equal("", parsed.UserID);
        Assert.Equal("", parsed.Password);
    }

    [Fact]
    public void SqlAuth_GeneratesCredentials_AndDisablesIntegratedSecurity()
    {
        var parsed = new SqlConnectionStringBuilder(new DatabaseConnectionStringFactory().Create(SqlSettings()));

        Assert.False(parsed.IntegratedSecurity);
        Assert.Equal("app_login", parsed.UserID);
        Assert.Equal("s3cret", parsed.Password);
    }

    [Fact]
    public void SqlAuth_RoundTripsPasswordWithSpecialCharacters()
    {
        const string password = ";\"=@#! space\\/and's";
        var settings = SqlSettings(password);

        var cs = new DatabaseConnectionStringFactory().Create(settings);
        var parsed = new SqlConnectionStringBuilder(cs);

        Assert.Equal(password, parsed.Password);
    }

    [Fact]
    public void Create_SetsEncryptAndTrustServerCertificate()
    {
        var parsed = new SqlConnectionStringBuilder(new DatabaseConnectionStringFactory().Create(SqlSettings()));

        Assert.True(parsed.Encrypt);
        Assert.True(parsed.TrustServerCertificate);
    }

    [Fact]
    public void Create_UsesDefaultFiveSecondConnectTimeout()
    {
        var parsed = new SqlConnectionStringBuilder(new DatabaseConnectionStringFactory().Create(SqlSettings()));

        Assert.Equal(5, parsed.ConnectTimeout);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(300, 120)]
    public void Create_ClampsConnectTimeout(int requested, int expected)
    {
        var parsed = new SqlConnectionStringBuilder(new DatabaseConnectionStringFactory().Create(SqlSettings(), requested));

        Assert.Equal(expected, parsed.ConnectTimeout);
    }

    [Fact]
    public void Create_PreservesInstanceAndLocalhostServerSyntax()
    {
        var factory = new DatabaseConnectionStringFactory();

        foreach (var server in new[] { "SERVER\\SQLEXPRESS", ".\\SQLEXPRESS", "192.168.100.185", "localhost" })
        {
            var settings = new DatabaseSettings
            {
                Server = server,
                Database = "PVSQLDBN",
                AuthenticationMode = DatabaseAuthenticationMode.Windows
            };

            var cs = new SqlConnectionStringBuilder(factory.Create(settings));

            Assert.Equal(server, cs.DataSource);
        }
    }
}
