using InventoryDashboard;
using InventoryDashboard.Domain;

namespace InventoryDashboard.Tests;

/// <summary>In-memory registry source so tests never touch the real HKCU hive.</summary>
internal sealed class FakeRegistryValuesSource : IRegistryValuesSource
{
    private readonly Dictionary<string, Dictionary<string, object?>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public FakeRegistryValuesSource WithKey(string path, (string Name, object? Value)[] values)
    {
        _keys[path] = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        return this;
    }

    public IReadOnlyDictionary<string, object?>? ReadValues(string subKeyPath)
        => _keys.TryGetValue(subKeyPath, out var values) ? values : null;
}

public class RegistryDatabaseSettingsProviderTests
{
    private const string NetworkPath = @"Software\Techware\DataPath\network";

    private static RegistryDatabaseSettingsProvider Provider(params (string Name, object? Value)[] values)
        => new(new FakeRegistryValuesSource().WithKey(NetworkPath, values));

    [Theory]
    [InlineData("0", DatabaseAuthenticationMode.Windows)]
    [InlineData("1", DatabaseAuthenticationMode.SqlServer)]
    [InlineData("2", DatabaseAuthenticationMode.SqlServer)]
    public void TryLoad_InterpretsDbAuthent(string dbAuthent, DatabaseAuthenticationMode expected)
    {
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN"),
            ("dbUser", "inv_ro"),
            ("dbPassword", "s3cret"),
            ("dbAuthent", dbAuthent)).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Ready, result.Status);
        Assert.Equal(expected, result.Settings!.AuthenticationMode);
    }

    [Fact]
    public void TryLoad_MissingDbAuthent_DefaultsToWindows()
    {
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Ready, result.Status);
        Assert.Equal(DatabaseAuthenticationMode.Windows, result.Settings!.AuthenticationMode);
    }

    [Fact]
    public void TryLoad_KeyAbsent_IsNotConfigured()
    {
        var result = new RegistryDatabaseSettingsProvider(new FakeRegistryValuesSource()).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.NotConfigured, result.Status);
        Assert.Null(result.Settings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryLoad_MissingDbServer_IsInvalid(string dbServer)
    {
        var result = Provider(
            ("dbServer", dbServer),
            ("dbName", "PVSQLDBN")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Invalid, result.Status);
    }

    [Fact]
    public void TryLoad_MissingDbName_IsInvalid()
    {
        var result = Provider(("dbServer", "HPWIN11")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Invalid, result.Status);
    }

    [Fact]
    public void TryLoad_WindowsAuth_EmptyCredentials_IsValid()
    {
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN"),
            ("dbUser", ""),
            ("dbPassword", ""),
            ("dbAuthent", "0")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Ready, result.Status);
        Assert.Equal(DatabaseAuthenticationMode.Windows, result.Settings!.AuthenticationMode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryLoad_SqlAuth_MissingUser_IsInvalid(string dbUser)
    {
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN"),
            ("dbUser", dbUser),
            ("dbPassword", "s3cret"),
            ("dbAuthent", "1")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Invalid, result.Status);
    }

    [Fact]
    public void TryLoad_SqlAuth_MissingPassword_IsInvalid()
    {
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN"),
            ("dbUser", "inv_ro"),
            ("dbPassword", ""),
            ("dbAuthent", "1")).TryLoad();

        Assert.Equal(DatabaseSettingsLoadStatus.Invalid, result.Status);
    }

    [Fact]
    public void TryLoad_TrimsServerDatabaseAndUser_ButNotPassword()
    {
        var result = Provider(
            ("dbServer", "  HPWIN11  "),
            ("dbName", "  PVSQLDBN "),
            ("dbUser", " inv_ro "),
            ("dbPassword", "  has spaces  "),
            ("dbAuthent", "1")).TryLoad();

        Assert.Equal("HPWIN11", result.Settings!.Server);
        Assert.Equal("PVSQLDBN", result.Settings.Database);
        Assert.Equal("inv_ro", result.Settings.UserName);
        Assert.Equal("  has spaces  ", result.Settings.Password);
    }

    [Fact]
    public void TryLoad_PreservesPasswordSpecialCharacters()
    {
        const string tricky = ";\"=@#! P@ss w/rd ;=\"'";
        var result = Provider(
            ("dbServer", "HPWIN11"),
            ("dbName", "PVSQLDBN"),
            ("dbUser", "inv_ro"),
            ("dbPassword", tricky),
            ("dbAuthent", "1")).TryLoad();

        Assert.Equal(tricky, result.Settings!.Password);
    }
}
