using Microsoft.Data.SqlClient;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryDashboard;

/// <summary>Runtime configuration loaded from the local, git-ignored appsettings.json.</summary>
public sealed class AppConfig
{
    public ConnectionConfig Connection { get; set; } = new();
    public FilterConfig Filters { get; set; } = new();
    public ReportingConfig Reporting { get; set; } = new();
    public OrganizationConfig Organization { get; set; } = new();
    public ReplenishmentConfig Replenishment { get; set; } = new();

    public sealed class ConnectionConfig
    {
        public string Server { get; set; } = "HPWIN11";
        public string Database { get; set; } = "PVSQLDBN";
        public bool IntegratedSecurity { get; set; }
        public string User { get; set; } = "";
        public string Password { get; set; } = "";
        public bool Encrypt { get; set; } = true;
        public bool TrustServerCertificate { get; set; } = true;
        public int CommandTimeoutSeconds { get; set; } = 30;

        public string BuildConnectionString()
        {
            var password = Environment.GetEnvironmentVariable("INVENTORY_DB_PASSWORD") ?? Password;
            var builder = new SqlConnectionStringBuilder
            {
                DataSource = Server,
                InitialCatalog = Database,
                IntegratedSecurity = IntegratedSecurity,
                Encrypt = Encrypt,
                TrustServerCertificate = TrustServerCertificate,
                ApplicationName = "InventoryDashboard",
                ConnectTimeout = Math.Clamp(CommandTimeoutSeconds, 5, 120)
            };

            if (!IntegratedSecurity)
            {
                builder.UserID = User;
                builder.Password = password;
            }

            return builder.ConnectionString;
        }
    }

    public sealed class FilterConfig
    {
        public bool ExcludeInactive { get; set; } = true;
        public bool ExcludeItemClass4 { get; set; } = true;
    }

    public sealed class ReportingConfig
    {
        /// <summary>ISO 4217 code used to label monetary values (for example TTD or USD).</summary>
        public string CurrencyCode { get; set; } = "TTD";

        /// <summary>Days after the newest sales date at which the dashboard warns that figures are stale.</summary>
        public int StaleDataWarningDays { get; set; } = 3;
    }

    /// <summary>Optional buyer identity printed on purchase orders and count sheets. Left blank the
    /// print headers show only the document title, so the app stays organization-neutral.</summary>
    public sealed class OrganizationConfig
    {
        public string Name { get; set; } = "";
        public string Address { get; set; } = "";
        public string Phone { get; set; } = "";
    }

    public sealed class ReplenishmentConfig
    {
        public int LeadTimeDays { get; set; } = 7;
        public int SafetyStockDays { get; set; } = 7;
        public int TargetCoverDays { get; set; } = 30;
    }

    [JsonIgnore]
    public string? ConfigurationWarning { get; private set; }

    [JsonIgnore]
    public string ConfigPath { get; private set; } = "";

    /// <summary>True when a JSON configuration file existed on disk and was parsed. Lets the
    /// startup resolver distinguish a genuinely absent file from the defaults returned by Load.</summary>
    [JsonIgnore]
    public bool ConfigFileExists { get; private set; }

    /// <summary>
    /// Per-user configuration home. Kept outside the install directory so a rebuild, a repair, or a
    /// read-only <c>Program Files</c> install can never lose the operator's target or credentials.
    /// </summary>
    public static string UserConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "InventoryDashboard", "appsettings.json");

    public static AppConfig Load(string? explicitPath = null)
    {
        string path;
        if (explicitPath is not null)
        {
            path = explicitPath;
        }
        else
        {
            path = UserConfigPath;
            if (!File.Exists(path))
            {
                // Adopt a configuration an earlier build kept next to the executable, so upgrading
                // does not send the operator back through the settings screen.
                var legacy = new[]
                    {
                        Path.Combine(AppContext.BaseDirectory, "appsettings.json"),
                        Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")
                    }
                    .FirstOrDefault(File.Exists);

                if (legacy is not null) Adopt(legacy, path);
            }
        }

        if (!File.Exists(path))
            return new AppConfig { ConfigPath = path };

        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) ?? new AppConfig();
            config.ConfigPath = path;
            config.ConfigFileExists = true;
            return config;
        }
        catch (Exception ex)
        {
            return new AppConfig
            {
                ConfigurationWarning = $"appsettings.json could not be read: {ex.Message}",
                ConfigPath = path
            };
        }
    }

    /// <summary>Copies a legacy configuration into per-user storage. Failure is non-fatal: the
    /// operator falls back to the settings screen and nothing is overwritten.</summary>
    private static void Adopt(string legacyPath, string userPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(userPath);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            File.Copy(legacyPath, userPath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = ex; // The legacy file stays in place; the app reports the missing configuration.
        }
    }

    /// <summary>Saves just the server/database target, preserving the current credentials.</summary>
    public void SaveConnectionTarget(string server, string database)
        => SaveConnection(new ConnectionSettingsInput
        {
            Server = server,
            Database = database,
            IntegratedSecurity = Connection.IntegratedSecurity,
            User = Connection.User,
            Password = Connection.Password
        });

    /// <summary>Persists the full connection target including the authentication mode and,
    /// for SQL logins, the credentials. Blank user/password fields keep the stored values so
    /// the browser UI can leave the password untouched without ever showing it back.</summary>
    public void SaveConnection(ConnectionSettingsInput input)
    {
        var server = input.Server.Trim();
        var database = input.Database.Trim();
        if (string.IsNullOrWhiteSpace(server) || server.Length > 256)
            throw new ArgumentException("Enter a valid SQL Server name.", nameof(server));
        if (string.IsNullOrWhiteSpace(database) || database.Length > 128)
            throw new ArgumentException("Enter a valid database name.", nameof(database));

        // Validate that SqlClient accepts both values before changing the active configuration.
        _ = new SqlConnectionStringBuilder(Connection.BuildConnectionString())
        {
            DataSource = server,
            InitialCatalog = database
        }.ConnectionString;

        var path = string.IsNullOrWhiteSpace(ConfigPath)
            ? UserConfigPath
            : ConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + ".tmp";
        var previousServer = Connection.Server;
        var previousDatabase = Connection.Database;
        var previousIntegratedSecurity = Connection.IntegratedSecurity;
        var previousUser = Connection.User;
        var previousPassword = Connection.Password;
        try
        {
            Connection.Server = server;
            Connection.Database = database;
            Connection.IntegratedSecurity = input.IntegratedSecurity;
            if (input.IntegratedSecurity)
            {
                Connection.User = "";
                Connection.Password = "";
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(input.User)) Connection.User = input.User.Trim();
                if (!string.IsNullOrEmpty(input.Password)) Connection.Password = input.Password;
            }

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, path, true);
            ConfigurationWarning = null;
            ConfigPath = path;
            ConfigFileExists = true;
        }
        catch
        {
            Connection.Server = previousServer;
            Connection.Database = previousDatabase;
            Connection.IntegratedSecurity = previousIntegratedSecurity;
            Connection.User = previousUser;
            Connection.Password = previousPassword;
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
    }
}
