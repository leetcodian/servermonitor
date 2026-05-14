using ServerMonitor.Worker.Models;

namespace ServerMonitor.Worker.Services;

public sealed class AlertBuilder
{
    public IReadOnlyList<AlertRecord> Build(CollectorSnapshot snapshot, FileScanResult scan, IEnumerable<string> criticalProcesses, IEnumerable<string> criticalServices, string defaultOwner)
    {
        var alerts = new List<AlertRecord>();

        if (snapshot.Cpu.Current > 90)
        {
            alerts.Add(Create("CPU_HIGH", "critical", $"CPU usage is {snapshot.Cpu.Current}%", "cpu", snapshot.Cpu.Current, 90, defaultOwner));
        }

        if (snapshot.Memory.UsagePercent > 85)
        {
            alerts.Add(Create("MEMORY_HIGH", "critical", $"Memory usage is {snapshot.Memory.UsagePercent}%", "memory", snapshot.Memory.UsagePercent, 85, defaultOwner));
        }

        foreach (var disk in snapshot.Disks.Where(item => item.UsagePercent > 90))
        {
            alerts.Add(Create("DISK_HIGH", "critical", $"Disk {disk.MountPoint} usage is {disk.UsagePercent}%", "disk", disk.UsagePercent, 90, defaultOwner, new() { ["mountPoint"] = disk.MountPoint }, $"DISK_HIGH:{disk.MountPoint}"));
        }

        var processNames = snapshot.Processes.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var process in criticalProcesses)
        {
            if (!processNames.Contains(process))
            {
                alerts.Add(Create("PROCESS_STOPPED", "critical", $"Critical process {process} is not running", "process", 0, 1, defaultOwner, new() { ["processName"] = process }, $"PROCESS_STOPPED:{process}"));
            }
        }

        foreach (var service in criticalServices)
        {
            var current = snapshot.Services.FirstOrDefault(item => item.Name.Equals(service, StringComparison.OrdinalIgnoreCase) || item.DisplayName.Equals(service, StringComparison.OrdinalIgnoreCase));
            if (current is null || !current.Running)
            {
                alerts.Add(Create("SERVICE_DOWN", "critical", $"Critical service {service} is not running", "service", 0, 1, defaultOwner, new() { ["serviceName"] = service }, $"SERVICE_DOWN:{service}"));
            }
        }

        foreach (var folder in scan.Folders.Where(item => item.GrowthBytes > 1024L * 1024L * 1024L))
        {
            alerts.Add(Create("FOLDER_GROWTH", "warning", $"Folder {folder.Path} grew by more than 1 GB", "folder_growth", folder.GrowthBytes, 1024L * 1024L * 1024L, defaultOwner, new() { ["folderPath"] = folder.Path }, $"FOLDER_GROWTH:{folder.Path}"));
        }

        foreach (var file in scan.TopLargestFiles.Where(item => item.IsLarge))
        {
            alerts.Add(Create("LARGE_FILE", "warning", $"Large file detected: {file.Path}", "file_size_mb", file.SizeMb, null, defaultOwner, new() { ["filePath"] = file.Path }, $"LARGE_FILE:{file.Path}"));
        }

        return alerts;
    }

    private static AlertRecord Create(string type, string severity, string message, string? metricName, double? metricValue, double? thresholdValue, string owner, Dictionary<string, object?>? metadata = null, string? dedupeKey = null)
        => new()
        {
            AlertType = type,
            Severity = severity,
            Message = message,
            MetricName = metricName,
            MetricValue = metricValue,
            ThresholdValue = thresholdValue,
            Owner = owner,
            DedupeKey = dedupeKey ?? type,
            Metadata = metadata ?? []
        };
}
