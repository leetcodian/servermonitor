namespace ServerMonitor.Api.Options;

public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    public int Port { get; set; } = 4000;
    public string ServerName { get; set; } = "wmsdemo11.miebach.in";
    public DatabaseOptions Database { get; set; } = new();
}

public sealed class DatabaseOptions
{
    public string Host { get; set; } = "WMSDEMO";
    public string Instance { get; set; } = "SQLDEV2022";
    public int Port { get; set; } = 1433;
    public string Name { get; set; } = "servers";
    public string User { get; set; } = "sa";
    public string Password { get; set; } = "Miebach123";
}
