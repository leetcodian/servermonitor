namespace ServerMonitor.Worker.Models;

public sealed class CollectorSnapshot
{
    public CpuMetrics Cpu { get; set; } = new();
    public LoadMetrics Load { get; set; } = new();
    public MemoryMetrics Memory { get; set; } = new();
    public List<DiskMetrics> Disks { get; set; } = [];
    public DiskIoMetrics DiskIo { get; set; } = new();
    public NetworkMetrics Network { get; set; } = new();
    public UptimeMetrics Uptime { get; set; } = new();
    public ServerMetadata Server { get; set; } = new();
    public HardwareMetrics Hardware { get; set; } = new();
    public List<ProcessMetrics> Processes { get; set; } = [];
    public List<ServiceMetrics> Services { get; set; } = [];
}

public sealed class CpuMetrics
{
    public double Current { get; set; }
    public double Average { get; set; }
    public double Peak { get; set; }
    public int Cores { get; set; } = 1;
}

public sealed class LoadMetrics
{
    public double Avg1 { get; set; }
    public double Avg5 { get; set; }
    public double Avg15 { get; set; }
}

public sealed class MemoryMetrics
{
    public double TotalMb { get; set; }
    public double UsedMb { get; set; }
    public double FreeMb { get; set; }
    public double UsagePercent { get; set; }
}

public sealed class DiskMetrics
{
    public string MountPoint { get; set; } = string.Empty;
    public string Device { get; set; } = string.Empty;
    public double TotalGb { get; set; }
    public double UsedGb { get; set; }
    public double FreeGb { get; set; }
    public double UsagePercent { get; set; }
}

public sealed class DiskIoMetrics
{
    public double ReadMbPerSec { get; set; }
    public double WriteMbPerSec { get; set; }
    public double Iops { get; set; }
    public double? LatencyMs { get; set; }
    public double? QueueLength { get; set; }
}

public sealed class NetworkMetrics
{
    public double BytesSentPerSec { get; set; }
    public double BytesRecvPerSec { get; set; }
    public double InboundMbps { get; set; }
    public double OutboundMbps { get; set; }
    public double BandwidthUsageMbps { get; set; }
    public double PacketLossPercent { get; set; }
    public long NetworkErrors { get; set; }
    public int ActiveConnections { get; set; }
    public bool SpikeDetected { get; set; }
}

public sealed class UptimeMetrics
{
    public long BootTimeEpoch { get; set; }
    public long UptimeSeconds { get; set; }
    public bool UnexpectedRestartDetected { get; set; }
}

public sealed class ServerMetadata
{
    public string HostName { get; set; } = string.Empty;
    public string PrimaryIp { get; set; } = string.Empty;
    public string OsPlatform { get; set; } = string.Empty;
    public string OsRelease { get; set; } = string.Empty;
    public string OsArch { get; set; } = string.Empty;
    public string Region { get; set; } = "Unknown";
}

public sealed class HardwareMetrics
{
    public double? CpuTemperatureC { get; set; }
    public double? FanSpeedRpm { get; set; }
    public double? PowerUsageWatts { get; set; }
}

public sealed class ProcessMetrics
{
    public int Pid { get; set; }
    public string Name { get; set; } = string.Empty;
    public double CpuPercent { get; set; }
    public double MemoryMb { get; set; }
    public double MemoryPercent { get; set; }
    public int ThreadCount { get; set; }
    public string Status { get; set; } = string.Empty;
}

public sealed class ServiceMetrics
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string StartMode { get; set; } = string.Empty;
    public bool Running { get; set; }
}

public sealed class FileScanResult
{
    public List<FolderScanItem> Folders { get; set; } = [];
    public List<FileScanItem> Files { get; set; } = [];
    public List<DuplicateFileGroup> Duplicates { get; set; } = [];
    public List<FileScanItem> TopLargestFiles { get; set; } = [];
}

public sealed class FolderScanItem
{
    public string Path { get; set; } = string.Empty;
    public double SizeGb { get; set; }
    public int FileCount { get; set; }
    public int LargeFileCount { get; set; }
    public int StaleFileCount { get; set; }
    public long GrowthBytes { get; set; }
}

public sealed class FileScanItem
{
    public string Path { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public double SizeMb { get; set; }
    public long CreatedAtEpoch { get; set; }
    public long ModifiedAtEpoch { get; set; }
    public bool IsLarge { get; set; }
    public bool IsStale { get; set; }
}

public sealed class DuplicateFileGroup
{
    public string Hash { get; set; } = string.Empty;
    public int Count { get; set; }
    public List<string> Files { get; set; } = [];
}

public sealed class AlertRecord
{
    public string AlertType { get; set; } = string.Empty;
    public string DedupeKey { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? MetricName { get; set; }
    public double? MetricValue { get; set; }
    public double? ThresholdValue { get; set; }
    public string Owner { get; set; } = "Unassigned";
    public Dictionary<string, object?> Metadata { get; set; } = [];
}
