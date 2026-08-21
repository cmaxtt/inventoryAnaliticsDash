namespace InventoryDashboard.Domain;

/// <summary>How the application authenticates to SQL Server.</summary>
public enum DatabaseAuthenticationMode
{
    /// <summary>Windows integrated security (SSPI). No user/password required.</summary>
    Windows = 0,

    /// <summary>SQL Server login with a user name and password.</summary>
    SqlServer = 1
}

/// <summary>Structured SQL Server connection settings. This is the single model used by the
/// registry fallback, the connection-string factory, and the startup resolver. Values are
/// trimmed at the source where whitespace is not significant; the password is never trimmed
/// or otherwise altered so valid credentials cannot be silently broken.</summary>
public sealed class DatabaseSettings
{
    public string Server { get; set; } = string.Empty;

    public string Database { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public DatabaseAuthenticationMode AuthenticationMode { get; set; }
}
