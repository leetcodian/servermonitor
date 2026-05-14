using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using ServerMonitor.Worker.Models;
using ServerMonitor.Worker.Options;

namespace ServerMonitor.Worker.Services;

public sealed class MonitoringRepository
{
    private readonly SqlConnectionFactory _connectionFactory;
    private readonly CollectorOptions _options;

    public MonitoringRepository(SqlConnectionFactory connectionFactory, IOptions<CollectorOptions> options)
    {
        _connectionFactory = connectionFactory;
        _options = options.Value;
    }

    public async Task EnsureSchemaAsync()
    {
        await using var connection = _connectionFactory.CreateConnection();
        var schemaPath = ResolveSchemaPath();

        if (!File.Exists(schemaPath))
        {
            throw new FileNotFoundException("SQL Server schema file not found.", schemaPath);
        }

        var schemaSql = await File.ReadAllTextAsync(schemaPath);
        await connection.OpenAsync();
        await ExecuteScriptAsync(connection, schemaSql);
    }

    public async Task<long> EnsureServerAsync()
    {
        const string sql = """
            set nocount on;

            declare @result table (id bigint);

            update servers
            set host_name = @hostName,
                region = @region,
                updated_at = sysutcdatetime()
            output inserted.id into @result(id)
            where server_name = @serverName;

            if not exists (select 1 from @result)
            begin
                insert into servers (server_name, host_name, region)
                output inserted.id into @result(id)
                values (@serverName, @hostName, @region);
            end;

            select top 1 id from @result;
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteScalarAsync<long>(sql, new
        {
            serverName = _options.ServerName,
            hostName = _options.ServerName.Split(':')[0],
            region = _options.ServerRegion
        });
    }

    public async Task PurgeFileArtifactsAsync(long serverId)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync("delete from duplicate_file_groups where server_id = @serverId", new { serverId });
        await connection.ExecuteAsync("delete from file_reports where server_id = @serverId", new { serverId });
        await connection.ExecuteAsync("delete from folder_snapshots where server_id = @serverId", new { serverId });
    }

    public async Task<long> InsertSnapshotAsync(long serverId, CollectorSnapshot snapshot)
    {
        const string sql = """
            insert into metric_snapshots (
              server_id, cpu_current, cpu_average, cpu_peak, load_avg_1m, load_avg_5m, load_avg_15m, cpu_cores,
              memory_total_mb, memory_used_mb, memory_free_mb, memory_usage_percent, os_platform, os_release, os_arch,
              host_name, primary_ip, region, cpu_temperature_c, fan_speed_rpm, power_usage_watts, boot_time, uptime_seconds
            )
            output inserted.id
            values (
              @serverId, @cpuCurrent, @cpuAverage, @cpuPeak, @load1, @load5, @load15, @cores,
              @memoryTotal, @memoryUsed, @memoryFree, @memoryUsage, @osPlatform, @osRelease, @osArch,
              @hostName, @primaryIp, @region, @cpuTemperature, @fanSpeed, @powerUsage, @bootTime, @uptimeSeconds
            )
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.ExecuteScalarAsync<long>(sql, new
        {
            serverId,
            cpuCurrent = snapshot.Cpu.Current,
            cpuAverage = snapshot.Cpu.Average,
            cpuPeak = snapshot.Cpu.Peak,
            load1 = snapshot.Load.Avg1,
            load5 = snapshot.Load.Avg5,
            load15 = snapshot.Load.Avg15,
            cores = snapshot.Cpu.Cores,
            memoryTotal = snapshot.Memory.TotalMb,
            memoryUsed = snapshot.Memory.UsedMb,
            memoryFree = snapshot.Memory.FreeMb,
            memoryUsage = snapshot.Memory.UsagePercent,
            osPlatform = snapshot.Server.OsPlatform,
            osRelease = snapshot.Server.OsRelease,
            osArch = snapshot.Server.OsArch,
            hostName = snapshot.Server.HostName,
            primaryIp = snapshot.Server.PrimaryIp,
            region = snapshot.Server.Region,
            cpuTemperature = snapshot.Hardware.CpuTemperatureC,
            fanSpeed = snapshot.Hardware.FanSpeedRpm,
            powerUsage = snapshot.Hardware.PowerUsageWatts,
            bootTime = ToUtcDateTime(snapshot.Uptime.BootTimeEpoch),
            uptimeSeconds = snapshot.Uptime.UptimeSeconds
        });
    }

    public async Task InsertDetailsAsync(long serverId, long snapshotId, CollectorSnapshot snapshot, FileScanResult scan, IReadOnlyList<AlertRecord> alerts)
    {
        await using var connection = _connectionFactory.CreateConnection();
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

        foreach (var disk in snapshot.Disks)
        {
            await connection.ExecuteAsync(
                "insert into disk_usage_snapshots (snapshot_id, mount_point, device, total_gb, used_gb, free_gb, usage_percent) values (@snapshotId, @mountPoint, @device, @totalGb, @usedGb, @freeGb, @usagePercent)",
                new { snapshotId, disk.MountPoint, disk.Device, disk.TotalGb, disk.UsedGb, disk.FreeGb, disk.UsagePercent }, transaction);
        }

        await connection.ExecuteAsync(
            "insert into disk_io_snapshots (snapshot_id, read_mb_per_sec, write_mb_per_sec, iops, latency_ms, queue_length) values (@snapshotId, @read, @write, @iops, @latency, @queueLength)",
            new { snapshotId, read = snapshot.DiskIo.ReadMbPerSec, write = snapshot.DiskIo.WriteMbPerSec, iops = snapshot.DiskIo.Iops, latency = snapshot.DiskIo.LatencyMs, queueLength = snapshot.DiskIo.QueueLength }, transaction);

        await connection.ExecuteAsync(
            "insert into network_usage_snapshots (snapshot_id, bytes_sent_per_sec, bytes_recv_per_sec, inbound_mbps, outbound_mbps, bandwidth_usage_mbps, packet_loss_percent, network_errors, active_connections, spike_detected) values (@snapshotId, @sent, @recv, @inbound, @outbound, @bandwidth, @loss, @errors, @connections, @spike)",
            new { snapshotId, sent = snapshot.Network.BytesSentPerSec, recv = snapshot.Network.BytesRecvPerSec, inbound = snapshot.Network.InboundMbps, outbound = snapshot.Network.OutboundMbps, bandwidth = snapshot.Network.BandwidthUsageMbps, loss = snapshot.Network.PacketLossPercent, errors = snapshot.Network.NetworkErrors, connections = snapshot.Network.ActiveConnections, spike = snapshot.Network.SpikeDetected }, transaction);

        foreach (var process in snapshot.Processes)
        {
            await connection.ExecuteAsync(
                "insert into process_snapshots (snapshot_id, pid, process_name, cpu_percent, memory_mb, memory_percent, thread_count, status) values (@snapshotId, @pid, @name, @cpu, @memoryMb, @memoryPercent, @threadCount, @status)",
                new { snapshotId, process.Pid, process.Name, cpu = process.CpuPercent, memoryMb = process.MemoryMb, process.MemoryPercent, process.ThreadCount, process.Status }, transaction);
        }

        foreach (var service in snapshot.Services)
        {
            await connection.ExecuteAsync(
                "insert into service_snapshots (snapshot_id, service_name, display_name, status, start_mode, running) values (@snapshotId, @name, @displayName, @status, @startMode, @running)",
                new { snapshotId, service.Name, service.DisplayName, service.Status, service.StartMode, service.Running }, transaction);
        }

        foreach (var folder in scan.Folders)
        {
            await connection.ExecuteAsync(
                "insert into folder_snapshots (server_id, folder_path, size_gb, file_count, large_file_count, stale_file_count, growth_bytes) values (@serverId, @path, @sizeGb, @fileCount, @largeFileCount, @staleFileCount, @growthBytes)",
                new { serverId, path = folder.Path, folder.SizeGb, folder.FileCount, folder.LargeFileCount, folder.StaleFileCount, folder.GrowthBytes }, transaction);
        }

        foreach (var file in scan.Files)
        {
            await connection.ExecuteAsync(
                "insert into file_reports (server_id, file_path, directory_path, extension, file_size_mb, created_at_fs, modified_at_fs, is_large, is_stale) values (@serverId, @path, @directoryPath, @extension, @sizeMb, @createdAt, @modifiedAt, @isLarge, @isStale)",
                new
                {
                    serverId,
                    path = file.Path,
                    file.DirectoryPath,
                    file.Extension,
                    file.SizeMb,
                    createdAt = ToUtcDateTime(file.CreatedAtEpoch),
                    modifiedAt = ToUtcDateTime(file.ModifiedAtEpoch),
                    file.IsLarge,
                    file.IsStale
                },
                transaction);
        }

        foreach (var duplicate in scan.Duplicates)
        {
            await connection.ExecuteAsync(
                "insert into duplicate_file_groups (server_id, file_hash, duplicate_count, files_json) values (@serverId, @hash, @count, @files)",
                new { serverId, duplicate.Hash, duplicate.Count, files = JsonSerializer.Serialize(duplicate.Files) }, transaction);
        }

        await UpsertAlertsAsync(connection, transaction, serverId, alerts);
        await transaction.CommitAsync();
    }

    private static async Task UpsertAlertsAsync(SqlConnection connection, SqlTransaction transaction, long serverId, IReadOnlyList<AlertRecord> alerts)
    {
        var activeKeys = alerts.Select(item => item.DedupeKey).Distinct().ToArray();
        if (activeKeys.Length > 0)
        {
            await connection.ExecuteAsync(
                "update alerts set status = 'resolved', resolved_at = sysutcdatetime(), last_seen_at = sysutcdatetime() where server_id = @serverId and status = 'active' and dedupe_key not in @activeKeys",
                new { serverId, activeKeys }, transaction);
        }
        else
        {
            await connection.ExecuteAsync(
                "update alerts set status = 'resolved', resolved_at = sysutcdatetime(), last_seen_at = sysutcdatetime() where server_id = @serverId and status = 'active'",
                new { serverId }, transaction);
        }

        const string upsertSql = """
            update alerts
            set last_seen_at = sysutcdatetime(),
                resolved_at = null,
                severity = @severity,
                message = @message,
                metric_name = @metricName,
                metric_value = @metricValue,
                threshold_value = @thresholdValue,
                owner = coalesce(nullif(owner, ''), @owner),
                metadata = @metadata
            where server_id = @serverId and dedupe_key = @dedupeKey and status = 'active';

            if @@rowcount = 0
            begin
                insert into alerts (
                  server_id, created_at, first_seen_at, last_seen_at, resolved_at, alert_type, dedupe_key, severity, status, message,
                  metric_name, metric_value, threshold_value, acknowledged, acknowledged_at, acknowledged_by, owner, metadata
                ) values (
                  @serverId, sysutcdatetime(), sysutcdatetime(), sysutcdatetime(), null, @alertType, @dedupeKey, @severity, 'active', @message,
                  @metricName, @metricValue, @thresholdValue, 0, null, null, @owner, @metadata
                );
            end;
            """;

        foreach (var alert in alerts)
        {
            await connection.ExecuteAsync(
                upsertSql,
                new
                {
                    serverId,
                    alert.AlertType,
                    alert.DedupeKey,
                    alert.Severity,
                    alert.Message,
                    alert.MetricName,
                    alert.MetricValue,
                    alert.ThresholdValue,
                    alert.Owner,
                    metadata = JsonSerializer.Serialize(alert.Metadata)
                },
                transaction);
        }
    }

    private static DateTime ToUtcDateTime(long unixTimeSeconds)
        => DateTimeOffset.FromUnixTimeSeconds(unixTimeSeconds).UtcDateTime;

    private static string ResolveSchemaPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "database", "schema-sqlserver.sql"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "database", "schema-sqlserver.sql")
        }
        .Select(Path.GetFullPath);

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return candidates.First();
    }

    private static async Task ExecuteScriptAsync(SqlConnection connection, string script)
    {
        foreach (var batch in SplitSqlBatches(script))
        {
            if (!string.IsNullOrWhiteSpace(batch))
            {
                await connection.ExecuteAsync(batch);
            }
        }
    }

    private static IEnumerable<string> SplitSqlBatches(string script)
    {
        var builder = new StringBuilder();
        var lines = script.Replace("\r\n", "\n").Split('\n');

        foreach (var line in lines)
        {
            if (string.Equals(line.Trim(), "GO", StringComparison.OrdinalIgnoreCase))
            {
                if (builder.Length > 0)
                {
                    yield return builder.ToString();
                    builder.Clear();
                }

                continue;
            }

            builder.AppendLine(line);
        }

        if (builder.Length > 0)
        {
            yield return builder.ToString();
        }
    }
}
