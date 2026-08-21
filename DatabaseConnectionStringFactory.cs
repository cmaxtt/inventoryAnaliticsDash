using InventoryDashboard.Domain;
using Microsoft.Data.SqlClient;

namespace InventoryDashboard;

/// <summary>Builds SQL Server connection strings from structured settings without touching the
/// underlying driver's own keyword/value syntax, so passwords never need manual escaping.</summary>
public interface IDatabaseConnectionStringFactory
{
    string Create(DatabaseSettings settings, int connectTimeoutSeconds = 5);
}

/// <summary>
/// Builds connection strings with <see cref="SqlConnectionStringBuilder"/>. Encryption stays on
/// (modern SqlClient defaults to encrypt) with the server certificate trusted, which the POS
/// environment's self-signed SQL Server install requires. Connect timeout defaults to 5s to match
/// the legacy VB6 <c>.ConnectionTimeout = 5</c>.
/// </summary>
public sealed class DatabaseConnectionStringFactory : IDatabaseConnectionStringFactory
{
    private const string ApplicationName = "InventoryDashboard";

    public string Create(DatabaseSettings settings, int connectTimeoutSeconds = 5)
    {
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = settings.Server,
            InitialCatalog = settings.Database,
            ConnectTimeout = Math.Clamp(connectTimeoutSeconds, 1, 120),
            Encrypt = true,
            TrustServerCertificate = true,
            ApplicationName = ApplicationName
        };

        if (settings.AuthenticationMode == DatabaseAuthenticationMode.Windows)
        {
            builder.IntegratedSecurity = true;
        }
        else
        {
            builder.IntegratedSecurity = false;
            builder.UserID = settings.UserName;
            builder.Password = settings.Password;
        }

        return builder.ConnectionString;
    }
}
