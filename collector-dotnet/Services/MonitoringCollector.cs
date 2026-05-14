using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ServerMonitor.Worker.Models;
using ServerMonitor.Worker.Options;

namespace ServerMonitor.Worker.Services;

public sealed class MonitoringCollector
{
    private readonly CollectorOptions _options;
    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<(DateTimeOffset At, double Value)> _loadHistory = new();
    private long? _lastBootTimeEpoch;

    public MonitoringCollector(IOptions<CollectorOptions> options)
    {
        _options = options.Value;
    }

    public async Task<CollectorSnapshot> CollectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var raw = await CollectViaPowerShellAsync(cancellationToken);
        var cpuCurrent = Clamp(raw.CpuCurrent, 0, 100);
        var cpuCores = Math.Max(raw.CpuCores, 1);
        var loadSample = raw.LoadSample > 0 ? raw.LoadSample : cpuCurrent / 100D * cpuCores;
        var bootTimeEpoch = raw.BootTime > 0 ? raw.BootTime : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var unexpectedRestartDetected = _lastBootTimeEpoch.HasValue && _lastBootTimeEpoch.Value != bootTimeEpoch;
        _lastBootTimeEpoch = bootTimeEpoch;

        var cpuAverage = PushCpu(cpuCurrent);
        var cpuPeak = _cpuHistory.Count == 0 ? cpuCurrent : Round(_cpuHistory.Max());
        var load = PushLoad(loadSample);

        var totalMb = Round(raw.MemoryTotalMb);
        var freeMb = Round(raw.MemoryFreeMb);
        var usedMb = Round(Math.Max(totalMb - freeMb, 0));
        var usagePercent = totalMb > 0 ? Round(usedMb * 100D / totalMb) : 0;
        var outboundMbps = Round(raw.NetworkSentPerSec * 8D / 1024D / 1024D);
        var inboundMbps = Round(raw.NetworkRecvPerSec * 8D / 1024D / 1024D);

        return new CollectorSnapshot
        {
            Cpu = new CpuMetrics
            {
                Current = cpuCurrent,
                Average = cpuAverage,
                Peak = cpuPeak,
                Cores = cpuCores
            },
            Load = load,
            Memory = new MemoryMetrics
            {
                TotalMb = totalMb,
                UsedMb = usedMb,
                FreeMb = freeMb,
                UsagePercent = usagePercent
            },
            Disks = raw.Disks
                .Select(item => new DiskMetrics
                {
                    MountPoint = item.MountPoint ?? string.Empty,
                    Device = string.IsNullOrWhiteSpace(item.Device) ? item.MountPoint ?? string.Empty : item.Device,
                    TotalGb = Round(item.TotalGb),
                    UsedGb = Round(item.UsedGb),
                    FreeGb = Round(item.FreeGb),
                    UsagePercent = Round(item.UsagePercent)
                })
                .ToList(),
            DiskIo = new DiskIoMetrics
            {
                ReadMbPerSec = Round(raw.DiskReadBytesPerSec / 1024D / 1024D),
                WriteMbPerSec = Round(raw.DiskWriteBytesPerSec / 1024D / 1024D),
                Iops = Round(raw.DiskIops),
                LatencyMs = raw.DiskLatencyMs > 0 ? Round(raw.DiskLatencyMs) : null,
                QueueLength = raw.DiskQueueLength > 0 ? Round(raw.DiskQueueLength) : null
            },
            Network = new NetworkMetrics
            {
                BytesSentPerSec = Round(raw.NetworkSentPerSec),
                BytesRecvPerSec = Round(raw.NetworkRecvPerSec),
                InboundMbps = inboundMbps,
                OutboundMbps = outboundMbps,
                BandwidthUsageMbps = Round(inboundMbps + outboundMbps),
                PacketLossPercent = Round(raw.PacketLossPercent),
                NetworkErrors = Math.Max(raw.NetworkErrors, 0),
                ActiveConnections = Math.Max(raw.ActiveConnections, 0),
                SpikeDetected = inboundMbps + outboundMbps > 100
            },
            Uptime = new UptimeMetrics
            {
                BootTimeEpoch = bootTimeEpoch,
                UptimeSeconds = Math.Max(raw.UptimeSeconds > 0 ? raw.UptimeSeconds : DateTimeOffset.UtcNow.ToUnixTimeSeconds() - bootTimeEpoch, 0),
                UnexpectedRestartDetected = unexpectedRestartDetected
            },
            Server = new ServerMetadata
            {
                HostName = string.IsNullOrWhiteSpace(raw.HostName) ? _options.ServerName.Split(':')[0] : raw.HostName,
                PrimaryIp = raw.PrimaryIp ?? string.Empty,
                OsPlatform = raw.OsPlatform ?? "Windows",
                OsRelease = raw.OsRelease ?? string.Empty,
                OsArch = raw.OsArch ?? string.Empty,
                Region = _options.ServerRegion
            },
            Hardware = new HardwareMetrics
            {
                CpuTemperatureC = raw.CpuTemperatureC.HasValue && raw.CpuTemperatureC.Value > 0 ? Round(raw.CpuTemperatureC.Value) : null,
                FanSpeedRpm = raw.FanSpeedRpm.HasValue && raw.FanSpeedRpm.Value > 0 ? Round(raw.FanSpeedRpm.Value) : null,
                PowerUsageWatts = raw.PowerUsageWatts.HasValue && raw.PowerUsageWatts.Value > 0 ? Round(raw.PowerUsageWatts.Value) : null
            },
            Processes = raw.Processes
                .OrderByDescending(item => item.CpuPercent)
                .ThenByDescending(item => item.MemoryMb)
                .Take(20)
                .Select(item => new ProcessMetrics
                {
                    Pid = item.Pid,
                    Name = item.Name ?? "unknown",
                    CpuPercent = Round(item.CpuPercent),
                    MemoryMb = Round(item.MemoryMb),
                    MemoryPercent = Round(item.MemoryPercent),
                    ThreadCount = item.ThreadCount,
                    Status = item.Status ?? "unknown"
                })
                .ToList(),
            Services = raw.Services
                .Select(item => new ServiceMetrics
                {
                    Name = item.Name ?? "unknown",
                    DisplayName = string.IsNullOrWhiteSpace(item.DisplayName) ? item.Name ?? "unknown" : item.DisplayName,
                    Status = item.Status ?? "unknown",
                    StartMode = item.StartMode ?? "unknown",
                    Running = item.Running
                })
                .ToList()
        };
    }

    private async Task<RawSnapshot> CollectViaPowerShellAsync(CancellationToken cancellationToken)
    {
        var useRemote = _options.CollectionMode.Equals("remote", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(_options.RemoteHost)
            && !string.IsNullOrWhiteSpace(_options.RemoteUsername)
            && !string.IsNullOrWhiteSpace(_options.RemotePassword);
        if (useRemote)
        {
            var failures = new List<string>();
            foreach (var target in GetRemoteTargets())
            {
                try
                {
                    return await ExecuteScriptAsync(
                        BuildRemoteMetricsScript(target, _options.RemoteUsername, _options.RemotePassword),
                        cancellationToken);
                }
                catch (Exception ex)
                {
                    failures.Add($"{target}: {ex.Message}");
                }
            }

            throw new InvalidOperationException($"Remote collection failed for all targets. {string.Join(" | ", failures)}");
        }

        return await ExecuteScriptAsync(BuildCoreMetricsScript(), cancellationToken);
    }

    private async Task<RawSnapshot> ExecuteScriptAsync(string script, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-Command");
        startInfo.ArgumentList.Add(script);

        using var process = new Process { StartInfo = startInfo };
        process.Start();

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(cancellationToken);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"PowerShell collector failed: {stderr}");
        }

        if (string.IsNullOrWhiteSpace(stdout))
        {
            throw new InvalidOperationException("PowerShell collector returned no output.");
        }

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var snapshot = JsonSerializer.Deserialize<RawSnapshot>(stdout.Trim(), options);
        if (snapshot is null)
        {
            throw new InvalidOperationException("Failed to deserialize collector output.");
        }

        return snapshot;
    }

    private IEnumerable<string> GetRemoteTargets()
    {
        var serverNameHost = _options.ServerName.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        return new[]
        {
            _options.RemoteHost,
            _options.SourceHostLock,
            _options.SourceIpLock,
            serverNameHost
        }
        .Where(item => !string.IsNullOrWhiteSpace(item))
        .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private string BuildCoreMetricsScript()
    {
        var serviceNames = string.Join(",", _options.CriticalServices.Select(item => $"'{EscapePowerShell(item)}'"));

        var script = """
            $serviceNames = @(__SERVICES__)
            $cpu = $null
            $utilitySamples = (Get-Counter '\Processor Information(_Total)\% Processor Utility' -SampleInterval 1 -MaxSamples 2 -ErrorAction SilentlyContinue).CounterSamples
            if ($utilitySamples) {
              $cpu = [double](($utilitySamples | Select-Object -Last 1).CookedValue)
            }
            if ($cpu -eq $null) {
              $cpuSamples = (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 2 -ErrorAction SilentlyContinue).CounterSamples
              if ($cpuSamples) {
                $cpu = [double](($cpuSamples | Select-Object -Last 1).CookedValue)
              }
            }
            if ($cpu -eq $null) {
              $perfCpu = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction SilentlyContinue | Select-Object -First 1
              if ($perfCpu -and $perfCpu.PercentProcessorTime -ne $null) {
                $cpu = [double]$perfCpu.PercentProcessorTime
              }
            }
            if ($cpu -eq $null -or [double]::IsNaN([double]$cpu)) { $cpu = 0 }
            $cpu = [Math]::Round([Math]::Max([Math]::Min([double]$cpu, 100), 0), 2)

            $os = Get-CimInstance Win32_OperatingSystem
            $cs = Get-CimInstance Win32_ComputerSystem
            $bootDateTime = if ($os.LastBootUpTime -is [datetime]) {
              [datetime]$os.LastBootUpTime
            } else {
              [System.Management.ManagementDateTimeConverter]::ToDateTime([string]$os.LastBootUpTime)
            }
            $logicalCores = [int]$env:NUMBER_OF_PROCESSORS
            if ($logicalCores -lt 1) { $logicalCores = 1 }
            $primaryIp = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
              Where-Object { $_.IPAddress -ne '127.0.0.1' -and $_.IPAddress -notlike '169.254*' } |
              Select-Object -First 1 -ExpandProperty IPAddress

            $netRows = @(Get-CimInstance Win32_PerfFormattedData_Tcpip_NetworkInterface -ErrorAction SilentlyContinue)
            $networkSent = ($netRows | Measure-Object -Property BytesSentPersec -Sum).Sum
            if (-not $networkSent) { $networkSent = 0 }
            $networkRecv = ($netRows | Measure-Object -Property BytesReceivedPersec -Sum).Sum
            if (-not $networkRecv) { $networkRecv = 0 }

            $adapterStats = @(Get-NetAdapterStatistics -ErrorAction SilentlyContinue)
            $rxErrors = ($adapterStats | Measure-Object -Property ReceivedPacketErrors -Sum).Sum
            if (-not $rxErrors) { $rxErrors = 0 }
            $txErrors = ($adapterStats | Measure-Object -Property OutboundPacketErrors -Sum).Sum
            if (-not $txErrors) { $txErrors = 0 }
            $rxDrops = ($adapterStats | Measure-Object -Property ReceivedDiscardedPackets -Sum).Sum
            if (-not $rxDrops) { $rxDrops = 0 }
            $txDrops = ($adapterStats | Measure-Object -Property OutboundDiscardedPackets -Sum).Sum
            if (-not $txDrops) { $txDrops = 0 }
            $rxPackets = ($adapterStats | Measure-Object -Property ReceivedUnicastPackets -Sum).Sum
            if (-not $rxPackets) { $rxPackets = 0 }
            $txPackets = ($adapterStats | Measure-Object -Property SentUnicastPackets -Sum).Sum
            if (-not $txPackets) { $txPackets = 0 }
            $totalPackets = $rxPackets + $txPackets
            $totalDrops = $rxDrops + $txDrops
            $packetLossPercent = if ($totalPackets -gt 0) { [Math]::Round(($totalDrops / $totalPackets) * 100, 4) } else { 0 }
            $networkErrors = [int64]($rxErrors + $txErrors + $totalDrops)
            $activeConnections = (Get-NetTCPConnection -State Established -ErrorAction SilentlyContinue | Measure-Object).Count

            $diskPerf = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'" -ErrorAction SilentlyContinue | Select-Object -First 1
            $diskReadBytes = if ($diskPerf -and $diskPerf.DiskReadBytesPerSec -ne $null) { [double]$diskPerf.DiskReadBytesPerSec } else { 0 }
            $diskWriteBytes = if ($diskPerf -and $diskPerf.DiskWriteBytesPerSec -ne $null) { [double]$diskPerf.DiskWriteBytesPerSec } else { 0 }
            $diskIops = if ($diskPerf -and $diskPerf.DiskTransfersPerSec -ne $null) { [double]$diskPerf.DiskTransfersPerSec } else { 0 }
            $diskLatencyMs = if ($diskPerf -and $diskPerf.AvgDisksecPerTransfer -ne $null) { [Math]::Round([double]$diskPerf.AvgDisksecPerTransfer * 1000, 2) } else { 0 }
            $diskQueueLength = if ($diskPerf -and $diskPerf.CurrentDiskQueueLength -ne $null) { [Math]::Round([double]$diskPerf.CurrentDiskQueueLength, 2) } else { 0 }

            $disks = Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3" -ErrorAction SilentlyContinue | ForEach-Object {
              [PSCustomObject]@{
                mountPoint = $_.DeviceID
                device = if ($_.VolumeName) { $_.VolumeName } else { $_.DeviceID }
                totalGb = [Math]::Round($_.Size / 1GB, 2)
                usedGb = [Math]::Round(($_.Size - $_.FreeSpace) / 1GB, 2)
                freeGb = [Math]::Round($_.FreeSpace / 1GB, 2)
                usagePercent = if ($_.Size -gt 0) { [Math]::Round((($_.Size - $_.FreeSpace) / $_.Size) * 100, 2) } else { 0 }
              }
            }

            $totalMemoryMb = [Math]::Round($os.TotalVisibleMemorySize / 1024, 2)
            $firstSample = Get-Process -ErrorAction SilentlyContinue | Select-Object Id, ProcessName, CPU, WorkingSet64, Threads, Responding
            Start-Sleep -Milliseconds 900
            $secondSample = Get-Process -ErrorAction SilentlyContinue | Select-Object Id, ProcessName, CPU, WorkingSet64, Threads, Responding
            $firstByPid = @{}
            foreach ($entry in $firstSample) {
              $firstByPid[$entry.Id] = $entry
            }
            $processes = foreach ($proc in $secondSample) {
              if (-not $firstByPid.ContainsKey($proc.Id)) { continue }
              $previous = $firstByPid[$proc.Id]
              $prevCpu = if ($previous.CPU -ne $null) { [double]$previous.CPU } else { 0 }
              $currCpu = if ($proc.CPU -ne $null) { [double]$proc.CPU } else { 0 }
              $cpuDelta = $currCpu - $prevCpu
              if ($cpuDelta -lt 0) { $cpuDelta = 0 }
              $cpuPercent = [Math]::Round(($cpuDelta / 0.9 / $logicalCores) * 100, 2)
              $memoryMb = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
              $memoryPercent = if ($totalMemoryMb -gt 0) { [Math]::Round(($memoryMb / $totalMemoryMb) * 100, 3) } else { 0 }
              $threadCount = if ($proc.Threads) { @($proc.Threads).Count } else { 0 }
              [PSCustomObject]@{
                pid = $proc.Id
                name = $proc.ProcessName + '.exe'
                cpuPercent = $cpuPercent
                memoryMb = $memoryMb
                memoryPercent = $memoryPercent
                threadCount = $threadCount
                status = if ($proc.Responding -eq $false) { 'not-responding' } else { 'running' }
              }
            }
            $processTop = @($processes | Sort-Object @{Expression='cpuPercent';Descending=$true}, @{Expression='memoryMb';Descending=$true} | Select-Object -First 20)

            $serviceRows = foreach ($serviceName in $serviceNames) {
              $svc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue | Select-Object -First 1
              if ($null -eq $svc) {
                [PSCustomObject]@{
                  name = $serviceName
                  displayName = $serviceName
                  status = 'not-found'
                  startMode = 'unknown'
                  running = $false
                }
              } else {
                $safeName = $svc.Name.Replace("'", "''")
                $svcWmi = Get-CimInstance Win32_Service -Filter "Name='$safeName'" -ErrorAction SilentlyContinue | Select-Object -First 1
                [PSCustomObject]@{
                  name = $svc.Name
                  displayName = $svc.DisplayName
                  status = [string]$svc.Status
                  startMode = if ($svcWmi) { [string]$svcWmi.StartMode } else { 'unknown' }
                  running = [bool]($svc.Status -eq 'Running')
                }
              }
            }

            $tempSensor = Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature -ErrorAction SilentlyContinue | Select-Object -First 1
            $cpuTemp = if ($tempSensor -and $tempSensor.CurrentTemperature) {
              [Math]::Round(($tempSensor.CurrentTemperature / 10) - 273.15, 2)
            } else {
              $null
            }
            $fanSensor = Get-CimInstance Win32_Fan -ErrorAction SilentlyContinue | Measure-Object -Property DesiredSpeed -Average
            $fanSpeed = if ($fanSensor.Average) { [Math]::Round($fanSensor.Average, 2) } else { $null }
            $powerMeter = Get-CimInstance -Namespace root/cimv2 -ClassName Win32_PerfFormattedData_Counters_PowerMeter -ErrorAction SilentlyContinue | Measure-Object -Property Power -Average
            $powerUsage = if ($powerMeter.Average) { [Math]::Round($powerMeter.Average, 2) } else { $null }

            $uptimeSeconds = [Math]::Max([int64](([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) - ([DateTimeOffset]$bootDateTime).ToUnixTimeSeconds()), 0)
            $loadSample = [Math]::Round(($cpu / 100 * [Math]::Max($logicalCores, 1)), 2)

            [PSCustomObject]@{
              cpuCurrent = [Math]::Round($cpu, 2)
              cpuCores = $logicalCores
              loadSample = $loadSample
              memoryTotalMb = $totalMemoryMb
              memoryFreeMb = [Math]::Round($os.FreePhysicalMemory / 1024, 2)
              bootTime = ([DateTimeOffset]$bootDateTime).ToUnixTimeSeconds()
              uptimeSeconds = $uptimeSeconds
              hostName = [string]$cs.Name
              primaryIp = [string]$primaryIp
              osPlatform = [string]$os.Caption
              osRelease = [string]$os.Version
              osArch = [string]$os.OSArchitecture
              networkSentPerSec = [Math]::Round($networkSent, 2)
              networkRecvPerSec = [Math]::Round($networkRecv, 2)
              packetLossPercent = $packetLossPercent
              networkErrors = $networkErrors
              activeConnections = $activeConnections
              diskReadBytesPerSec = [Math]::Round($diskReadBytes, 2)
              diskWriteBytesPerSec = [Math]::Round($diskWriteBytes, 2)
              diskIops = [Math]::Round($diskIops, 2)
              diskLatencyMs = [Math]::Round($diskLatencyMs, 2)
              diskQueueLength = [Math]::Round($diskQueueLength, 2)
              cpuTemperatureC = $cpuTemp
              fanSpeedRpm = $fanSpeed
              powerUsageWatts = $powerUsage
              disks = $disks
              processes = $processTop
              services = $serviceRows
            } | ConvertTo-Json -Depth 8 -Compress
            """;

        return script.Replace("__SERVICES__", serviceNames);
    }

    private string BuildRemoteMetricsScript(string host, string username, string password)
    {
        var coreScript = BuildCoreMetricsScript();

        return $$"""
            $remoteHost = '{{EscapePowerShell(host)}}'
            $sec = ConvertTo-SecureString '{{EscapePowerShell(password)}}' -AsPlainText -Force
            $cred = New-Object System.Management.Automation.PSCredential ('{{EscapePowerShell(username)}}', $sec)
            $remoteScript = @'
            {{coreScript}}
            '@

            Invoke-Command -ComputerName $remoteHost -Credential $cred -Authentication Negotiate -ScriptBlock ([ScriptBlock]::Create($remoteScript))
            """;
    }

    private double PushCpu(double value)
    {
        _cpuHistory.Enqueue(value);
        while (_cpuHistory.Count > 60)
        {
            _cpuHistory.Dequeue();
        }

        return Round(_cpuHistory.Average());
    }

    private LoadMetrics PushLoad(double value)
    {
        var now = DateTimeOffset.UtcNow;
        _loadHistory.Enqueue((now, value));

        while (_loadHistory.Count > 0 && _loadHistory.Peek().At < now.AddMinutes(-15))
        {
            _loadHistory.Dequeue();
        }

        return new LoadMetrics
        {
            Avg1 = AverageLoad(now.AddMinutes(-1), value),
            Avg5 = AverageLoad(now.AddMinutes(-5), value),
            Avg15 = AverageLoad(now.AddMinutes(-15), value)
        };
    }

    private double AverageLoad(DateTimeOffset cutoff, double fallback)
    {
        var values = _loadHistory.Where(item => item.At >= cutoff).Select(item => item.Value).ToArray();
        return values.Length == 0 ? Round(fallback) : Round(values.Average());
    }

    private static string EscapePowerShell(string value) => (value ?? string.Empty).Replace("'", "''");
    private static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    private static double Clamp(double value, double min, double max) => Math.Min(Math.Max(value, min), max);

    private sealed class RawSnapshot
    {
        public double CpuCurrent { get; set; }
        public int CpuCores { get; set; }
        public double LoadSample { get; set; }
        public double MemoryTotalMb { get; set; }
        public double MemoryFreeMb { get; set; }
        public long BootTime { get; set; }
        public long UptimeSeconds { get; set; }
        public string? HostName { get; set; }
        public string? PrimaryIp { get; set; }
        public string? OsPlatform { get; set; }
        public string? OsRelease { get; set; }
        public string? OsArch { get; set; }
        public double NetworkSentPerSec { get; set; }
        public double NetworkRecvPerSec { get; set; }
        public double PacketLossPercent { get; set; }
        public long NetworkErrors { get; set; }
        public int ActiveConnections { get; set; }
        public double DiskReadBytesPerSec { get; set; }
        public double DiskWriteBytesPerSec { get; set; }
        public double DiskIops { get; set; }
        public double DiskLatencyMs { get; set; }
        public double DiskQueueLength { get; set; }
        public double? CpuTemperatureC { get; set; }
        public double? FanSpeedRpm { get; set; }
        public double? PowerUsageWatts { get; set; }
        public List<RawDisk> Disks { get; set; } = [];
        public List<RawProcess> Processes { get; set; } = [];
        public List<RawService> Services { get; set; } = [];
    }

    private sealed class RawDisk
    {
        public string? MountPoint { get; set; }
        public string? Device { get; set; }
        public double TotalGb { get; set; }
        public double UsedGb { get; set; }
        public double FreeGb { get; set; }
        public double UsagePercent { get; set; }
    }

    private sealed class RawProcess
    {
        public int Pid { get; set; }
        public string? Name { get; set; }
        public double CpuPercent { get; set; }
        public double MemoryMb { get; set; }
        public double MemoryPercent { get; set; }
        public int ThreadCount { get; set; }
        public string? Status { get; set; }
    }

    private sealed class RawService
    {
        public string? Name { get; set; }
        public string? DisplayName { get; set; }
        public string? Status { get; set; }
        public string? StartMode { get; set; }
        public bool Running { get; set; }
    }
}
