using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using ServerMonitor.Worker.Options;

namespace ServerMonitor.Worker.Services;

public sealed class SqlConnectionFactory
{
    private readonly string _connectionString;

    public SqlConnectionFactory(IOptions<CollectorOptions> options)
    {
        var db = options.Value.Database;
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = BuildDataSource(db.Host, db.Instance, db.Port),
            InitialCatalog = db.Name,
            UserID = db.User,
            Password = db.Password,
            Encrypt = true,
            TrustServerCertificate = true
        };

        _connectionString = builder.ConnectionString;
    }

    public SqlConnection CreateConnection() => new(_connectionString);

    private static string BuildDataSource(string host, string? instance, int port)
    {
        var trimmedHost = host?.Trim() ?? string.Empty;
        var trimmedInstance = instance?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(trimmedInstance))
        {
            return $"{trimmedHost}\\{trimmedInstance}";
        }

        return trimmedHost.Contains('\\', StringComparison.Ordinal)
            ? trimmedHost
            : $"{trimmedHost},{port}";
    }
}
