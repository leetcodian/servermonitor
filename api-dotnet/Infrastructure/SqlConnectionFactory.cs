using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using ServerMonitor.Api.Options;

namespace ServerMonitor.Api.Infrastructure;

public sealed class SqlConnectionFactory
{
    private readonly string _connectionString;

    public SqlConnectionFactory(IOptions<MonitoringOptions> options)
    {
        var database = options.Value.Database;
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = BuildDataSource(database.Host, database.Instance, database.Port),
            InitialCatalog = database.Name,
            UserID = database.User,
            Password = database.Password,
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
