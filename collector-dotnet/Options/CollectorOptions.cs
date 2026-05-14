namespace ServerMonitor.Worker.Options;

public sealed class CollectorOptions
{
    public const string SectionName = "Collector";

    public DatabaseOptions Database { get; set; } = new();
    public string ServerName { get; set; } = "wmsdemo11.miebach.in";
    public int SampleIntervalSeconds { get; set; } = 60;
    public int DetailRefreshEveryCycles { get; set; } = 30;
    public int FileScanEveryCycles { get; set; } = 15;
    public int LargeFileThresholdMb { get; set; } = 500;
    public int StaleFileDays { get; set; } = 90;
    public string CollectionMode { get; set; } = "local";
    public List<string> CriticalProcesses { get; set; } = [];
    public List<string> CriticalServices { get; set; } = [];
    public string DefaultAlertOwner { get; set; } = "DevOps";
    public string ServerRegion { get; set; } = "Unknown";
    public string SourceHostLock { get; set; } = string.Empty;
    public string SourceIpLock { get; set; } = string.Empty;
    public List<string> WatchDirectories { get; set; } = [];
    public string RemoteHost { get; set; } = string.Empty;
    public string RemoteUsername { get; set; } = string.Empty;
    public string RemotePassword { get; set; } = string.Empty;
    public int RemoteCommandTimeoutMs { get; set; } = 45000;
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
