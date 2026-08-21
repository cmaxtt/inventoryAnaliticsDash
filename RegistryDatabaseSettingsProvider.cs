using InventoryDashboard.Domain;
using Microsoft.Win32;
using System.Security;

namespace InventoryDashboard;

/// <summary>Reads raw values under a HKCU sub-key. Abstracted so unit tests can supply
/// an in-memory source instead of the real Registry.</summary>
public interface IRegistryValuesSource
{
    /// <summary>Returns the values under <paramref name="subKeyPath"/>, or null when the key
    /// does not exist. Keys are matched case-insensitively, mirroring the Registry.</summary>
    IReadOnlyDictionary<string, object?>? ReadValues(string subKeyPath);
}

/// <summary>Production source backed by <c>Microsoft.Win32.Registry</c> (HKEY_CURRENT_USER).</summary>
public sealed class RegistryValuesSource : IRegistryValuesSource
{
    public IReadOnlyDictionary<string, object?>? ReadValues(string subKeyPath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
        if (key is null) return null;

        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in key.GetValueNames())
            values[name] = key.GetValue(name);
        return values;
    }
}

/// <summary>Outcome of reading the legacy Techware registry settings.</summary>
public enum DatabaseSettingsLoadStatus
{
    /// <summary>The registry sub-key does not exist on this machine.</summary>
    NotConfigured,

    /// <summary>The sub-key exists but required values are missing or unusable.</summary>
    Invalid,

    /// <summary>A structurally valid configuration was found.</summary>
    Ready
}

/// <summary>Result of a registry load that never throws for ordinary "not configured" states.</summary>
public sealed record DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus Status, DatabaseSettings? Settings);

/// <summary>
/// Reads the legacy Techware POS connection settings from
/// <c>HKCU\Software\Techware\DataPath\network</c> (the VB6 helper implicitly prefixed the
/// <c>Software\</c> node). The registry is a first-install fallback only; once settings are
/// accepted they are persisted into the application's normal JSON configuration.
/// </summary>
public sealed class RegistryDatabaseSettingsProvider : IRegistryDatabaseSettingsProvider
{
    /// <summary>HKCU path (without the hive root). The legacy VB6 QueryValue helper prepended
    /// <c>Software\</c> to the caller-supplied path.</summary>
    internal const string RegistrySubKeyPath = @"Software\Techware\DataPath\network";

    private readonly IRegistryValuesSource _valuesSource;

    public RegistryDatabaseSettingsProvider()
        : this(new RegistryValuesSource())
    {
    }

    internal RegistryDatabaseSettingsProvider(IRegistryValuesSource valuesSource)
        => _valuesSource = valuesSource;

    public DatabaseSettingsLoadResult TryLoad()
    {
        try
        {
            var values = _valuesSource.ReadValues(RegistrySubKeyPath);
            if (values is null)
                return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.NotConfigured, null);

            // dbAuthent: 0 (or absent/unparseable) = Windows integrated security; anything
            // else = SQL Server authentication. Matches the VB6 Val()/If..Else convention.
            var authRaw = values.TryGetValue("dbAuthent", out var auth) ? auth?.ToString()?.Trim() : null;
            var authMode = int.TryParse(authRaw, out var authValue) && authValue != 0
                ? DatabaseAuthenticationMode.SqlServer
                : DatabaseAuthenticationMode.Windows;

            var server = Trim(values, "dbServer");
            var database = Trim(values, "dbName");
            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database))
                return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null);

            var username = Trim(values, "dbUser");
            var password = values.TryGetValue("dbPassword", out var pw) ? pw?.ToString() ?? string.Empty : string.Empty;

            if (authMode == DatabaseAuthenticationMode.SqlServer &&
                (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)))
                return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null);

            return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Ready, new DatabaseSettings
            {
                Server = server,
                Database = database,
                UserName = username ?? string.Empty,
                Password = password,
                AuthenticationMode = authMode
            });
        }
        catch (UnauthorizedAccessException)
        {
            return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null);
        }
        catch (SecurityException)
        {
            return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null);
        }
        catch (IOException)
        {
            return new DatabaseSettingsLoadResult(DatabaseSettingsLoadStatus.Invalid, null);
        }
    }

    private static string? Trim(IReadOnlyDictionary<string, object?> values, string name)
        => values.TryGetValue(name, out var value) ? value?.ToString()?.Trim() : null;
}

/// <summary>Test seam for the registry fallback.</summary>
public interface IRegistryDatabaseSettingsProvider
{
    DatabaseSettingsLoadResult TryLoad();
}
