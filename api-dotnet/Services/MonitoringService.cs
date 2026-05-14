using System.Globalization;
using Dapper;
using ServerMonitor.Api.Infrastructure;
using ServerMonitor.Api.Models;

namespace ServerMonitor.Api.Services;

public sealed class MonitoringService
{
    private readonly SqlConnectionFactory _connectionFactory;

    public MonitoringService(SqlConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<object?> GetOverviewAsync(string serverName, TimeFilter timeFilter)
    {
        var server = await GetServerAsync(serverName);
        if (server is null)
        {
            return null;
        }

        var temporal = BuildTemporalClause("captured_at", "snapshot", timeFilter);
        var trendTemporal = BuildTemporalClause("ms.captured_at", "trend", timeFilter, "14 days");

        var snapshotParams = new DynamicParameters(new { serverId = server.Id });
        snapshotParams.AddDynamicParams(temporal.Parameters);

        var trendParams = new DynamicParameters(new { serverId = server.Id });
        trendParams.AddDynamicParams(trendTemporal.Parameters);

        const string overviewQuery = """
            with latest_snapshot as (
              select top 1 *
              from metric_snapshots
              where server_id = @serverId/**temporal**/
              order by captured_at desc
            )
            select
              ls.id,
              ls.captured_at,
              ls.cpu_current, ls.cpu_average, ls.cpu_peak,
              ls.load_avg_1m, ls.load_avg_5m, ls.load_avg_15m, ls.cpu_cores,
              ls.memory_total_mb, ls.memory_used_mb, ls.memory_free_mb, ls.memory_usage_percent,
              ls.os_platform, ls.os_release, ls.os_arch, ls.host_name, ls.primary_ip, ls.region,
              ls.cpu_temperature_c, ls.fan_speed_rpm, ls.power_usage_watts,
              ls.boot_time, ls.uptime_seconds,
              n.bytes_sent_per_sec, n.bytes_recv_per_sec, n.inbound_mbps, n.outbound_mbps, n.bandwidth_usage_mbps,
              n.packet_loss_percent, n.network_errors, n.active_connections, n.spike_detected,
              dio.read_mb_per_sec, dio.write_mb_per_sec, dio.iops, dio.latency_ms, dio.queue_length
            from latest_snapshot ls
            left join network_usage_snapshots n on n.snapshot_id = ls.id
            left join disk_io_snapshots dio on dio.snapshot_id = ls.id
            """;

        const string diskQuery = """
            select mount_point, total_gb, used_gb, free_gb, usage_percent
            from disk_usage_snapshots
            where snapshot_id = (
              select top 1 id
              from metric_snapshots
              where server_id = @serverId/**temporal**/
              order by captured_at desc
            )
            order by mount_point
            """;

        const string diskTrendQuery = """
            select
              dus.mount_point,
              round(
                (max(dus.used_gb) - min(dus.used_gb))
                / case
                    when datediff(second, min(ms.captured_at), max(ms.captured_at)) <= 0 then 1.0
                    else datediff(second, min(ms.captured_at), max(ms.captured_at)) / 86400.0
                  end,
                2
              ) as growth_gb_per_day
            from disk_usage_snapshots dus
            join metric_snapshots ms on ms.id = dus.snapshot_id
            where ms.server_id = @serverId/**temporal**/
            group by dus.mount_point
            """;

        await using var connection = _connectionFactory.CreateConnection();
        var snapshot = await connection.QuerySingleOrDefaultAsync(overviewQuery.Replace("/**temporal**/", temporal.Clause), snapshotParams);
        var disks = (await connection.QueryAsync(diskQuery.Replace("/**temporal**/", temporal.Clause), snapshotParams)).ToList();
        var diskTrend = (await connection.QueryAsync(diskTrendQuery.Replace("/**temporal**/", trendTemporal.Clause), trendParams)).ToList();

        return new
        {
            serverId = server.Id,
            serverInfo = new
            {
                server_name = server.ServerName,
                host_name = GetValue(snapshot, "host_name") ?? server.HostName,
                region = GetValue(snapshot, "region") ?? server.Region ?? "Unknown",
                os_platform = GetValue(snapshot, "os_platform") ?? string.Empty,
                os_release = GetValue(snapshot, "os_release") ?? string.Empty,
                os_arch = GetValue(snapshot, "os_arch") ?? string.Empty,
                primary_ip = GetValue(snapshot, "primary_ip") ?? string.Empty
            },
            snapshot,
            disks = WithDiskForecast(disks, diskTrend)
        };
    }

    public async Task<IEnumerable<dynamic>> GetTimeseriesAsync(string serverName, string period, int hours, TimeFilter timeFilter, int? windowMinutes)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var minutes = windowMinutes.GetValueOrDefault();
        var liveInterval = minutes > 0 ? $"{minutes} minutes" : $"{hours} hours";
        var config = period switch
        {
            "live" => (Interval: liveInterval, Aggregate: false),
            "weekly" => (Interval: "7 days", Aggregate: true),
            "monthly" => (Interval: "30 days", Aggregate: true),
            _ => (Interval: minutes > 0 ? liveInterval : $"{hours} hours", Aggregate: false)
        };

        var temporal = BuildTemporalClause("ms.captured_at", "timeseries", timeFilter, config.Interval);
        var parameters = new DynamicParameters(new { serverId });
        parameters.AddDynamicParams(temporal.Parameters);

        var query = config.Aggregate
            ? """
              select
                cast(ms.captured_at as date) as captured_at,
                round(avg(cast(ms.cpu_current as float)), 2) as cpu_current,
                round(avg(cast(ms.cpu_average as float)), 2) as cpu_average,
                round(avg(cast(ms.memory_usage_percent as float)), 2) as memory_usage_percent,
                round(avg(cast(ms.load_avg_1m as float)), 2) as load_avg_1m,
                round(avg(cast(ms.load_avg_5m as float)), 2) as load_avg_5m,
                round(avg(cast(ms.load_avg_15m as float)), 2) as load_avg_15m,
                round(avg(cast(coalesce(n.inbound_mbps, 0) as float)), 2) as inbound_mbps,
                round(avg(cast(coalesce(n.outbound_mbps, 0) as float)), 2) as outbound_mbps,
                round(avg(cast(coalesce(n.bandwidth_usage_mbps, 0) as float)), 2) as bandwidth_usage_mbps,
                round(avg(cast(coalesce(n.packet_loss_percent, 0) as float)), 3) as packet_loss_percent,
                round(avg(cast(coalesce(n.network_errors, 0) as float)), 2) as network_errors,
                round(avg(cast(coalesce(n.active_connections, 0) as float)), 2) as active_connections,
                round(avg(cast(coalesce(dio.read_mb_per_sec, 0) as float)), 2) as disk_read_mb_per_sec,
                round(avg(cast(coalesce(dio.write_mb_per_sec, 0) as float)), 2) as disk_write_mb_per_sec,
                round(avg(cast(coalesce(dio.iops, 0) as float)), 2) as disk_iops,
                round(avg(cast(coalesce(dio.latency_ms, 0) as float)), 2) as disk_latency_ms,
                round(avg(cast(coalesce(dio.queue_length, 0) as float)), 2) as disk_queue_length
              from metric_snapshots ms
              left join network_usage_snapshots n on n.snapshot_id = ms.id
              left join disk_io_snapshots dio on dio.snapshot_id = ms.id
              where ms.server_id = @serverId/**temporal**/
              group by cast(ms.captured_at as date)
              order by captured_at
              """
            : """
              select
                ms.captured_at,
                ms.cpu_current,
                ms.cpu_average,
                ms.memory_usage_percent,
                ms.load_avg_1m,
                ms.load_avg_5m,
                ms.load_avg_15m,
                n.inbound_mbps,
                n.outbound_mbps,
                n.bandwidth_usage_mbps,
                n.packet_loss_percent,
                n.network_errors,
                n.active_connections,
                dio.read_mb_per_sec as disk_read_mb_per_sec,
                dio.write_mb_per_sec as disk_write_mb_per_sec,
                dio.iops as disk_iops,
                dio.latency_ms as disk_latency_ms,
                dio.queue_length as disk_queue_length
              from metric_snapshots ms
              left join network_usage_snapshots n on n.snapshot_id = ms.id
              left join disk_io_snapshots dio on dio.snapshot_id = ms.id
              where ms.server_id = @serverId/**temporal**/
              order by ms.captured_at
              """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(query.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    public Task<IEnumerable<dynamic>> GetTopProcessesAsync(string serverName, TimeFilter timeFilter)
        => QueryLatestSnapshotDataAsync(
            serverName,
            timeFilter,
            """
            select top (20) process_name, cpu_percent, memory_mb, memory_percent, thread_count, status
            from process_snapshots
            where snapshot_id = (
              select top 1 id
              from metric_snapshots
              where server_id = @serverId/**temporal**/
              order by captured_at desc
            )
            order by cpu_percent desc, memory_mb desc
            """);

    public Task<IEnumerable<dynamic>> GetServiceHealthAsync(string serverName, TimeFilter timeFilter)
        => QueryLatestSnapshotDataAsync(
            serverName,
            timeFilter,
            """
            select service_name, display_name, status, start_mode, running
            from service_snapshots
            where snapshot_id = (
              select top 1 id
              from metric_snapshots
              where server_id = @serverId/**temporal**/
              order by captured_at desc
            )
            order by running asc, service_name
            """);

    public async Task<IEnumerable<dynamic>> GetLargestFilesAsync(string serverName, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var temporal = BuildTemporalClause("captured_at", "files", timeFilter, "1 day");
        var parameters = new DynamicParameters(new { serverId });
        parameters.AddDynamicParams(temporal.Parameters);

        const string query = """
            with latest_files as (
              select
                file_path,
                directory_path,
                file_size_mb,
                modified_at_fs,
                is_large,
                is_stale,
                row_number() over (partition by file_path order by captured_at desc) as rn
              from file_reports
              where server_id = @serverId/**temporal**/
            )
            select top (15) file_path, directory_path, file_size_mb, modified_at_fs, is_large, is_stale
            from latest_files
            where rn = 1
            order by file_size_mb desc, file_path
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(query.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    public async Task<IEnumerable<dynamic>> GetLargestFoldersAsync(string serverName, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var temporal = BuildTemporalClause("captured_at", "folders", timeFilter);
        var parameters = new DynamicParameters(new { serverId });
        parameters.AddDynamicParams(temporal.Parameters);

        const string query = """
            with latest_folders as (
              select
                folder_path,
                size_gb,
                file_count,
                large_file_count,
                stale_file_count,
                growth_bytes,
                captured_at,
                row_number() over (partition by folder_path order by captured_at desc) as rn
              from folder_snapshots
              where server_id = @serverId/**temporal**/
            )
            select top (20) folder_path, size_gb, file_count, large_file_count, stale_file_count, growth_bytes, captured_at
            from latest_folders
            where rn = 1
            order by size_gb desc, folder_path
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(query.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    public async Task<IEnumerable<dynamic>> GetAlertsAsync(string serverName, int limit, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var temporal = BuildTemporalClause("last_seen_at", "alerts", timeFilter);
        var parameters = new DynamicParameters(new { serverId, limit });
        parameters.AddDynamicParams(temporal.Parameters);

        const string query = """
            select top (@limit)
              first_seen_at,
              last_seen_at,
              created_at,
              alert_type,
              dedupe_key,
              severity,
              owner,
              acknowledged,
              acknowledged_at,
              acknowledged_by,
              round(datediff(second, first_seen_at, coalesce(resolved_at, sysutcdatetime())) / 60.0, 2) as duration_minutes,
              message,
              metric_name,
              metric_value,
              threshold_value,
              metadata
            from alerts
            where server_id = @serverId and status = 'active'/**temporal**/
            order by
              case lower(severity)
                when 'critical' then 1
                when 'warning' then 2
                else 3
              end,
              last_seen_at desc
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(query.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    public async Task<IEnumerable<dynamic>> GetResolvedAlertsAsync(string serverName, int limit, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var temporal = BuildTemporalClause("coalesce(resolved_at, last_seen_at)", "resolved", timeFilter);
        var parameters = new DynamicParameters(new { serverId, limit });
        parameters.AddDynamicParams(temporal.Parameters);

        const string query = """
            select top (@limit)
              first_seen_at,
              last_seen_at,
              resolved_at,
              created_at,
              alert_type,
              dedupe_key,
              severity,
              owner,
              acknowledged,
              acknowledged_at,
              acknowledged_by,
              round(datediff(second, first_seen_at, coalesce(resolved_at, sysutcdatetime())) / 60.0, 2) as duration_minutes,
              message,
              metric_name,
              metric_value,
              threshold_value,
              metadata
            from alerts
            where server_id = @serverId and status = 'resolved'/**temporal**/
            order by
              case when resolved_at is null then 1 else 0 end,
              resolved_at desc,
              last_seen_at desc
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(query.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    public async Task<object?> AcknowledgeAlertAsync(string serverName, string dedupeKey, string owner, string acknowledgedBy)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null || string.IsNullOrWhiteSpace(dedupeKey))
        {
            return null;
        }

        const string query = """
            update alerts
            set
              acknowledged = 1,
              acknowledged_at = sysutcdatetime(),
              acknowledged_by = @acknowledgedBy,
              owner = coalesce(nullif(@owner, ''), owner)
            output inserted.dedupe_key, inserted.acknowledged, inserted.acknowledged_at, inserted.acknowledged_by, inserted.owner
            where server_id = @serverId and dedupe_key = @dedupeKey and status = 'active'
            """;

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync(query, new { serverId, dedupeKey, acknowledgedBy, owner });
    }

    public async Task<IEnumerable<dynamic>> GetEventTimelineAsync(string serverName, int limit, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var detectedTemporal = BuildTemporalClause("first_seen_at", "detected", timeFilter, "30 days");
        var resolvedTemporal = BuildTemporalClause("resolved_at", "resolvedTimeline", timeFilter, "30 days");
        var acknowledgedTemporal = BuildTemporalClause("acknowledged_at", "acknowledged", timeFilter, "30 days");

        var parameters = new DynamicParameters(new { serverId, limit });
        parameters.AddDynamicParams(detectedTemporal.Parameters);
        parameters.AddDynamicParams(resolvedTemporal.Parameters);
        parameters.AddDynamicParams(acknowledgedTemporal.Parameters);

        const string query = """
            select top (@limit) *
            from (
              select
                first_seen_at as event_time,
                alert_type as event_type,
                severity,
                'detected' as phase,
                message
              from alerts
              where server_id = @serverId/**detected**/

              union all

              select
                resolved_at as event_time,
                alert_type as event_type,
                severity,
                'resolved' as phase,
                concat('Resolved: ', message) as message
              from alerts
              where server_id = @serverId and resolved_at is not null/**resolved**/

              union all

              select
                acknowledged_at as event_time,
                alert_type as event_type,
                severity,
                'acknowledged' as phase,
                concat('Acknowledged by ', coalesce(acknowledged_by, 'operator'), ': ', message) as message
              from alerts
              where server_id = @serverId and acknowledged = 1 and acknowledged_at is not null/**acknowledged**/
            ) events
            order by event_time desc
            """;

        await using var connection = _connectionFactory.CreateConnection();
        var sql = query
            .Replace("/**detected**/", detectedTemporal.Clause)
            .Replace("/**resolved**/", resolvedTemporal.Clause)
            .Replace("/**acknowledged**/", acknowledgedTemporal.Clause);

        return await connection.QueryAsync(sql, parameters);
    }

    public async Task<object?> GetReportSummaryAsync(string serverName, string period, TimeFilter timeFilter)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return null;
        }

        var interval = period switch
        {
            "live" => "1 day",
            "daily" => "1 day",
            "weekly" => "7 days",
            _ => "30 days"
        };

        var metricsTemporal = BuildTemporalClause("captured_at", "reportMetrics", timeFilter, interval);
        var diskTemporal = BuildTemporalClause("ms.captured_at", "reportDisk", timeFilter, interval);
        var alertsTemporal = BuildTemporalClause("created_at", "reportAlerts", timeFilter, interval);

        var metricsParams = new DynamicParameters(new { serverId });
        metricsParams.AddDynamicParams(metricsTemporal.Parameters);

        var diskParams = new DynamicParameters(new { serverId });
        diskParams.AddDynamicParams(diskTemporal.Parameters);

        var alertParams = new DynamicParameters(new { serverId });
        alertParams.AddDynamicParams(alertsTemporal.Parameters);

        const string metricsQuery = """
            select
              round(avg(cast(cpu_current as float)), 2) as avg_cpu,
              round(avg(cast(memory_usage_percent as float)), 2) as avg_memory,
              round(avg(cast(load_avg_1m as float)), 2) as avg_load_1m,
              round(avg(cast(load_avg_5m as float)), 2) as avg_load_5m,
              round(avg(cast(load_avg_15m as float)), 2) as avg_load_15m,
              round(max(cpu_peak), 2) as peak_cpu,
              round(max(memory_usage_percent), 2) as peak_memory
            from metric_snapshots
            where server_id = @serverId/**temporal**/
            """;

        const string diskGrowthQuery = """
            select
              mount_point,
              round(max(used_gb) - min(used_gb), 2) as growth_gb,
              round(
                (max(used_gb) - min(used_gb))
                / case
                    when datediff(second, min(ms.captured_at), max(ms.captured_at)) <= 0 then 1.0
                    else datediff(second, min(ms.captured_at), max(ms.captured_at)) / 86400.0
                  end,
                2
              ) as growth_gb_per_day,
              round(max(total_gb), 2) as total_gb,
              round(max(used_gb), 2) as current_used_gb
            from disk_usage_snapshots dus
            join metric_snapshots ms on ms.id = dus.snapshot_id
            where ms.server_id = @serverId/**temporal**/
            group by mount_point
            order by growth_gb desc
            """;

        const string alertQuery = """
            select alert_type, count(*) as total
            from alerts
            where server_id = @serverId/**temporal**/
            group by alert_type
            order by total desc
            """;

        var largestFiles = await GetLargestFilesAsync(serverName, timeFilter);

        await using var connection = _connectionFactory.CreateConnection();
        var metrics = await connection.QuerySingleOrDefaultAsync(metricsQuery.Replace("/**temporal**/", metricsTemporal.Clause), metricsParams);
        var diskGrowth = (await connection.QueryAsync(diskGrowthQuery.Replace("/**temporal**/", diskTemporal.Clause), diskParams)).ToList();
        var alerts = (await connection.QueryAsync(alertQuery.Replace("/**temporal**/", alertsTemporal.Clause), alertParams)).ToList();

        var diskForecast = diskGrowth.Select(row =>
        {
            var growthPerDay = AsDouble(row, "growth_gb_per_day");
            var remaining = Math.Max(AsDouble(row, "total_gb") - AsDouble(row, "current_used_gb"), 0D);
            return new
            {
                mount_point = GetValue(row, "mount_point"),
                growth_gb = AsDouble(row, "growth_gb"),
                growth_gb_per_day = growthPerDay,
                days_to_full = growthPerDay > 0 ? Math.Round(remaining / growthPerDay, 2) : (double?)null
            };
        });

        return new
        {
            period,
            filter = new { asOf = timeFilter.AsOf, from = timeFilter.From, to = timeFilter.To },
            metrics,
            diskGrowth,
            diskForecast,
            largestFiles,
            alerts
        };
    }

    private async Task<IEnumerable<dynamic>> QueryLatestSnapshotDataAsync(string serverName, TimeFilter timeFilter, string sql)
    {
        var serverId = await GetServerIdAsync(serverName);
        if (serverId is null)
        {
            return [];
        }

        var temporal = BuildTemporalClause("captured_at", "latest", timeFilter);
        var parameters = new DynamicParameters(new { serverId });
        parameters.AddDynamicParams(temporal.Parameters);

        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QueryAsync(sql.Replace("/**temporal**/", temporal.Clause), parameters);
    }

    private async Task<ServerRecord?> GetServerAsync(string serverName)
    {
        const string query = "select id, server_name as ServerName, host_name as HostName, region as Region from servers where server_name = @serverName";
        await using var connection = _connectionFactory.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<ServerRecord>(query, new { serverName });
    }

    private async Task<long?> GetServerIdAsync(string serverName)
    {
        var server = await GetServerAsync(serverName);
        return server?.Id;
    }

    private static TemporalClause BuildTemporalClause(string column, string prefix, TimeFilter timeFilter, string? fallbackInterval = null)
    {
        var clauseParts = new List<string>();
        var parameters = new DynamicParameters();
        var from = ParseUtcTimestamp(timeFilter.From);
        var to = ParseUtcTimestamp(timeFilter.To);
        var asOf = ParseUtcTimestamp(timeFilter.AsOf);

        if (from is not null)
        {
            clauseParts.Add($"{column} >= @{prefix}From");
            parameters.Add($"{prefix}From", from.Value);
        }

        if (to is not null)
        {
            clauseParts.Add($"{column} <= @{prefix}To");
            parameters.Add($"{prefix}To", to.Value);
        }

        if (asOf is not null)
        {
            clauseParts.Add($"{column} <= @{prefix}AsOf");
            parameters.Add($"{prefix}AsOf", asOf.Value);

            if (from is null && to is null && !string.IsNullOrWhiteSpace(fallbackInterval))
            {
                clauseParts.Add($"{column} >= @{prefix}LowerBound");
                parameters.Add($"{prefix}LowerBound", asOf.Value.Subtract(ParseInterval(fallbackInterval)));
            }
        }
        else if (from is null && to is null && !string.IsNullOrWhiteSpace(fallbackInterval))
        {
            clauseParts.Add($"{column} >= @{prefix}LowerBound");
            parameters.Add($"{prefix}LowerBound", DateTime.UtcNow.Subtract(ParseInterval(fallbackInterval)));
        }

        return new TemporalClause(clauseParts.Count == 0 ? string.Empty : $" and {string.Join(" and ", clauseParts)}", parameters);
    }

    private static DateTime? ParseUtcTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(
            value.Trim(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed))
        {
            return parsed.UtcDateTime;
        }

        throw new ArgumentException($"Invalid timestamp value '{value}'.");
    }

    private static TimeSpan ParseInterval(string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount))
        {
            throw new ArgumentException($"Unsupported interval value '{value}'.");
        }

        return parts[1].ToLowerInvariant() switch
        {
            "minute" or "minutes" => TimeSpan.FromMinutes(amount),
            "hour" or "hours" => TimeSpan.FromHours(amount),
            "day" or "days" => TimeSpan.FromDays(amount),
            _ => throw new ArgumentException($"Unsupported interval unit '{parts[1]}'.")
        };
    }

    private static IEnumerable<object> WithDiskForecast(IEnumerable<dynamic> disks, IEnumerable<dynamic> growthRows)
    {
        var growthByMount = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in growthRows)
        {
            var key = GetValue(row, "mount_point") ?? string.Empty;
            growthByMount[key] = AsDouble(row, "growth_gb_per_day");
        }

        return disks.Select(disk =>
        {
            var mountPoint = GetValue(disk, "mount_point") ?? string.Empty;
            var growthPerDay = Math.Round(growthByMount.TryGetValue(mountPoint, out double growthValue) ? growthValue : 0D, 2);
            var total = AsDouble(disk, "total_gb");
            var used = AsDouble(disk, "used_gb");
            var remaining = Math.Max(total - used, 0D);
            var daysToFull = growthPerDay > 0 ? Math.Round(remaining / growthPerDay, 2) : (double?)null;

            return new
            {
                mount_point = mountPoint,
                total_gb = total,
                used_gb = used,
                free_gb = AsDouble(disk, "free_gb"),
                usage_percent = AsDouble(disk, "usage_percent"),
                growth_gb_per_day = growthPerDay,
                days_to_full = daysToFull
            };
        });
    }

    private static string? GetValue(dynamic row, string name)
    {
        return GetRawValue(row, name)?.ToString();
    }

    private static double AsDouble(dynamic row, string name)
    {
        var value = GetRawValue(row, name);
        return value switch
        {
            null => 0D,
            double doubleValue => doubleValue,
            float floatValue => floatValue,
            decimal decimalValue => (double)decimalValue,
            int intValue => intValue,
            long longValue => longValue,
            short shortValue => shortValue,
            _ => double.TryParse(value.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double result) ? result : 0D
        };
    }

    private static object? GetRawValue(dynamic row, string name)
    {
        if (row is null)
        {
            return null;
        }

        if (row is IDictionary<string, object> dictionary && dictionary.TryGetValue(name, out var value))
        {
            return value is DBNull ? null : value;
        }

        return null;
    }

    private sealed record ServerRecord(long Id, string ServerName, string HostName, string Region);
    private sealed record TemporalClause(string Clause, DynamicParameters Parameters);
}
