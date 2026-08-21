using InventoryDashboard.Domain;
using Microsoft.Data.SqlClient;
using System.Diagnostics;

namespace InventoryDashboard;

/// <summary>Asynchronously validates that SQL Server is reachable and accepts the given settings.</summary>
public interface IDatabaseConnectionTester
{
    Task<DatabaseConnectionTestResult> TestAsync(
        DatabaseSettings settings,
        CancellationToken cancellationToken = default);

    Task<DatabaseConnectionTestResult> TestAsync(
        DatabaseSettings settings,
        int connectTimeoutSeconds,
        CancellationToken cancellationToken = default);
}

/// <summary>Outcome of a connectivity test. The message is user-safe: it never contains the
/// password and never reproduces the credential-bearing connection string.</summary>
public sealed record DatabaseConnectionTestResult(
    bool Success,
    string? Message = null,
    string? Server = null,
    string? Database = null,
    long ElapsedMilliseconds = 0,
    Exception? Exception = null)
{
    public static DatabaseConnectionTestResult Ok(string message, string server, string database, long elapsed)
        => new(true, message, server, database, elapsed);
    public static DatabaseConnectionTestResult Failed(string message, Exception? exception = null)
        => new(false, message, Exception: exception);
}

/// <summary>
/// Opens a connection asynchronously (no blocking <c>Open()</c>, no <c>Task.Result</c>) and
/// distinguishes common failures: unreachable server, login failure, missing database, timeout,
/// and invalid configuration.
/// </summary>
public sealed class DatabaseConnectionTester : IDatabaseConnectionTester
{
    private readonly IDatabaseConnectionStringFactory _connectionStringFactory;

    public DatabaseConnectionTester(IDatabaseConnectionStringFactory connectionStringFactory)
        => _connectionStringFactory = connectionStringFactory;

    public async Task<DatabaseConnectionTestResult> TestAsync(
        DatabaseSettings settings,
        CancellationToken cancellationToken = default)
        => await TestAsync(settings, 5, cancellationToken);

    public async Task<DatabaseConnectionTestResult> TestAsync(
        DatabaseSettings settings,
        int connectTimeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            var connectionString = _connectionStringFactory.Create(settings, connectTimeoutSeconds);
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            // Resolve the actual server/database names for diagnostics, mirroring the behavior
            // the settings screen already relied on. No schema changes, purely metadata.
            const string sql = "SELECT CAST(SERVERPROPERTY('ServerName') AS nvarchar(256)), DB_NAME();";
            await using var command = new SqlCommand(sql, connection) { CommandTimeout = connectTimeoutSeconds };
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var server = settings.Server;
            var database = settings.Database;
            if (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0)) server = reader.GetString(0);
                if (!reader.IsDBNull(1)) database = reader.GetString(1);
            }
            timer.Stop();

            return DatabaseConnectionTestResult.Ok(
                $"Connected to {server}/{database}.", server, database, timer.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SqlException ex)
        {
            return DatabaseConnectionTestResult.Failed(ClassifySqlError(ex), ex);
        }
        catch (FormatException ex)
        {
            return DatabaseConnectionTestResult.Failed(
                "The database settings are invalid. Check the server and database names.", ex);
        }
        catch (ArgumentException ex)
        {
            return DatabaseConnectionTestResult.Failed(
                "The database settings are invalid. Check the server and database names.", ex);
        }
        catch (InvalidOperationException ex)
        {
            return DatabaseConnectionTestResult.Failed(
                "The database connection could not be established.", ex);
        }
        catch (Exception ex)
        {
            return DatabaseConnectionTestResult.Failed(
                "The database connection failed. Check the server settings and try again.", ex);
        }
    }

    /// <summary>Maps common SqlClient/SQL Server error numbers to safe, non-credential text.</summary>
    private static string ClassifySqlError(SqlException ex)
    {
        // https://learn.microsoft.com/sql/relational-databases/errors-events/errors-and-events-reference-database-engine
        return ex.Number switch
        {
            -2 => "The connection attempt timed out. Check the server name and that SQL Server is reachable.",
            18456 or 18452 => "Login failed. Check the user name and password.",
            4060 => "The database could not be opened. Check the database name.",
            26 or 40 or 53 => "The server could not be reached. Check the server name, network, and SQL service.",
            _ => $"SQL Server reported an error (number {ex.Number}). Check the database settings."
        };
    }
}
