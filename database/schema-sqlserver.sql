IF OBJECT_ID(N'dbo.servers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.servers (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_name VARCHAR(255) NOT NULL,
        host_name VARCHAR(255) NOT NULL,
        region VARCHAR(120) NOT NULL CONSTRAINT DF_servers_region DEFAULT 'Unknown',
        created_at DATETIME2(0) NOT NULL CONSTRAINT DF_servers_created_at DEFAULT SYSUTCDATETIME(),
        updated_at DATETIME2(0) NOT NULL CONSTRAINT DF_servers_updated_at DEFAULT SYSUTCDATETIME()
    );

    CREATE UNIQUE INDEX UX_servers_server_name ON dbo.servers(server_name);
END;
GO

IF OBJECT_ID(N'dbo.metric_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.metric_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_id BIGINT NOT NULL,
        captured_at DATETIME2(0) NOT NULL CONSTRAINT DF_metric_snapshots_captured_at DEFAULT SYSUTCDATETIME(),
        cpu_current DECIMAL(5,2) NOT NULL,
        cpu_average DECIMAL(5,2) NOT NULL,
        cpu_peak DECIMAL(5,2) NOT NULL,
        load_avg_1m DECIMAL(8,2) NOT NULL CONSTRAINT DF_metric_snapshots_load_avg_1m DEFAULT 0,
        load_avg_5m DECIMAL(8,2) NOT NULL CONSTRAINT DF_metric_snapshots_load_avg_5m DEFAULT 0,
        load_avg_15m DECIMAL(8,2) NOT NULL CONSTRAINT DF_metric_snapshots_load_avg_15m DEFAULT 0,
        cpu_cores INT NOT NULL CONSTRAINT DF_metric_snapshots_cpu_cores DEFAULT 0,
        memory_total_mb DECIMAL(12,2) NOT NULL,
        memory_used_mb DECIMAL(12,2) NOT NULL,
        memory_free_mb DECIMAL(12,2) NOT NULL,
        memory_usage_percent DECIMAL(5,2) NOT NULL,
        os_platform VARCHAR(120) NULL,
        os_release VARCHAR(120) NULL,
        os_arch VARCHAR(50) NULL,
        host_name VARCHAR(255) NULL,
        primary_ip VARCHAR(64) NULL,
        region VARCHAR(120) NULL,
        cpu_temperature_c DECIMAL(6,2) NULL,
        fan_speed_rpm DECIMAL(12,2) NULL,
        power_usage_watts DECIMAL(12,2) NULL,
        boot_time DATETIME2(0) NOT NULL,
        uptime_seconds BIGINT NOT NULL,
        CONSTRAINT FK_metric_snapshots_servers FOREIGN KEY (server_id) REFERENCES dbo.servers(id)
    );

    CREATE INDEX IX_metric_snapshots_server_time ON dbo.metric_snapshots(server_id, captured_at DESC);
END;
GO

IF OBJECT_ID(N'dbo.disk_usage_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.disk_usage_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        snapshot_id BIGINT NOT NULL,
        mount_point VARCHAR(255) NOT NULL,
        device VARCHAR(255) NOT NULL,
        total_gb DECIMAL(12,2) NOT NULL,
        used_gb DECIMAL(12,2) NOT NULL,
        free_gb DECIMAL(12,2) NOT NULL,
        usage_percent DECIMAL(5,2) NOT NULL,
        CONSTRAINT FK_disk_usage_snapshots_metric_snapshots FOREIGN KEY (snapshot_id) REFERENCES dbo.metric_snapshots(id) ON DELETE CASCADE
    );
END;
GO

IF OBJECT_ID(N'dbo.network_usage_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.network_usage_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        snapshot_id BIGINT NOT NULL,
        bytes_sent_per_sec DECIMAL(18,2) NOT NULL,
        bytes_recv_per_sec DECIMAL(18,2) NOT NULL,
        inbound_mbps DECIMAL(12,2) NOT NULL CONSTRAINT DF_network_usage_snapshots_inbound_mbps DEFAULT 0,
        outbound_mbps DECIMAL(12,2) NOT NULL CONSTRAINT DF_network_usage_snapshots_outbound_mbps DEFAULT 0,
        bandwidth_usage_mbps DECIMAL(12,2) NOT NULL,
        packet_loss_percent DECIMAL(7,4) NOT NULL CONSTRAINT DF_network_usage_snapshots_packet_loss_percent DEFAULT 0,
        network_errors BIGINT NOT NULL CONSTRAINT DF_network_usage_snapshots_network_errors DEFAULT 0,
        active_connections INT NOT NULL CONSTRAINT DF_network_usage_snapshots_active_connections DEFAULT 0,
        spike_detected BIT NOT NULL CONSTRAINT DF_network_usage_snapshots_spike_detected DEFAULT 0,
        CONSTRAINT FK_network_usage_snapshots_metric_snapshots FOREIGN KEY (snapshot_id) REFERENCES dbo.metric_snapshots(id) ON DELETE CASCADE
    );
END;
GO

IF OBJECT_ID(N'dbo.disk_io_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.disk_io_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        snapshot_id BIGINT NOT NULL,
        read_mb_per_sec DECIMAL(12,2) NOT NULL CONSTRAINT DF_disk_io_snapshots_read_mb_per_sec DEFAULT 0,
        write_mb_per_sec DECIMAL(12,2) NOT NULL CONSTRAINT DF_disk_io_snapshots_write_mb_per_sec DEFAULT 0,
        iops DECIMAL(12,2) NOT NULL CONSTRAINT DF_disk_io_snapshots_iops DEFAULT 0,
        latency_ms DECIMAL(12,2) NULL,
        queue_length DECIMAL(12,2) NULL,
        CONSTRAINT FK_disk_io_snapshots_metric_snapshots FOREIGN KEY (snapshot_id) REFERENCES dbo.metric_snapshots(id) ON DELETE CASCADE
    );
END;
GO

IF OBJECT_ID(N'dbo.process_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.process_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        snapshot_id BIGINT NOT NULL,
        pid INT NOT NULL,
        process_name VARCHAR(255) NOT NULL,
        cpu_percent DECIMAL(7,2) NOT NULL,
        memory_mb DECIMAL(12,2) NOT NULL,
        memory_percent DECIMAL(7,3) NOT NULL CONSTRAINT DF_process_snapshots_memory_percent DEFAULT 0,
        thread_count INT NOT NULL CONSTRAINT DF_process_snapshots_thread_count DEFAULT 0,
        status VARCHAR(50) NOT NULL,
        CONSTRAINT FK_process_snapshots_metric_snapshots FOREIGN KEY (snapshot_id) REFERENCES dbo.metric_snapshots(id) ON DELETE CASCADE
    );
END;
GO

IF OBJECT_ID(N'dbo.service_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.service_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        snapshot_id BIGINT NOT NULL,
        service_name VARCHAR(255) NOT NULL,
        display_name VARCHAR(255) NOT NULL,
        status VARCHAR(50) NOT NULL,
        start_mode VARCHAR(50) NULL,
        running BIT NOT NULL CONSTRAINT DF_service_snapshots_running DEFAULT 0,
        CONSTRAINT FK_service_snapshots_metric_snapshots FOREIGN KEY (snapshot_id) REFERENCES dbo.metric_snapshots(id) ON DELETE CASCADE
    );

    CREATE INDEX IX_service_snapshots_snapshot ON dbo.service_snapshots(snapshot_id);
END;
GO

IF OBJECT_ID(N'dbo.folder_snapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.folder_snapshots (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_id BIGINT NOT NULL,
        captured_at DATETIME2(0) NOT NULL CONSTRAINT DF_folder_snapshots_captured_at DEFAULT SYSUTCDATETIME(),
        folder_path NVARCHAR(MAX) NOT NULL,
        size_gb DECIMAL(12,2) NOT NULL,
        file_count INT NOT NULL,
        large_file_count INT NOT NULL,
        stale_file_count INT NOT NULL,
        growth_bytes BIGINT NOT NULL CONSTRAINT DF_folder_snapshots_growth_bytes DEFAULT 0,
        CONSTRAINT FK_folder_snapshots_servers FOREIGN KEY (server_id) REFERENCES dbo.servers(id)
    );
END;
GO

IF OBJECT_ID(N'dbo.file_reports', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.file_reports (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_id BIGINT NOT NULL,
        captured_at DATETIME2(0) NOT NULL CONSTRAINT DF_file_reports_captured_at DEFAULT SYSUTCDATETIME(),
        file_path NVARCHAR(MAX) NOT NULL,
        directory_path NVARCHAR(MAX) NOT NULL,
        extension VARCHAR(50) NULL,
        file_size_mb DECIMAL(12,2) NOT NULL,
        created_at_fs DATETIME2(0) NOT NULL,
        modified_at_fs DATETIME2(0) NOT NULL,
        is_large BIT NOT NULL CONSTRAINT DF_file_reports_is_large DEFAULT 0,
        is_stale BIT NOT NULL CONSTRAINT DF_file_reports_is_stale DEFAULT 0,
        CONSTRAINT FK_file_reports_servers FOREIGN KEY (server_id) REFERENCES dbo.servers(id)
    );
END;
GO

IF OBJECT_ID(N'dbo.duplicate_file_groups', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.duplicate_file_groups (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_id BIGINT NOT NULL,
        captured_at DATETIME2(0) NOT NULL CONSTRAINT DF_duplicate_file_groups_captured_at DEFAULT SYSUTCDATETIME(),
        file_hash VARCHAR(128) NOT NULL,
        duplicate_count INT NOT NULL,
        files_json NVARCHAR(MAX) NOT NULL,
        CONSTRAINT FK_duplicate_file_groups_servers FOREIGN KEY (server_id) REFERENCES dbo.servers(id)
    );
END;
GO

IF OBJECT_ID(N'dbo.alerts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.alerts (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        server_id BIGINT NOT NULL,
        created_at DATETIME2(0) NOT NULL CONSTRAINT DF_alerts_created_at DEFAULT SYSUTCDATETIME(),
        first_seen_at DATETIME2(0) NOT NULL CONSTRAINT DF_alerts_first_seen_at DEFAULT SYSUTCDATETIME(),
        last_seen_at DATETIME2(0) NOT NULL CONSTRAINT DF_alerts_last_seen_at DEFAULT SYSUTCDATETIME(),
        resolved_at DATETIME2(0) NULL,
        alert_type VARCHAR(80) NOT NULL,
        dedupe_key VARCHAR(255) NOT NULL,
        severity VARCHAR(30) NOT NULL,
        status VARCHAR(20) NOT NULL CONSTRAINT DF_alerts_status DEFAULT 'active',
        message NVARCHAR(MAX) NOT NULL,
        metric_name VARCHAR(80) NULL,
        metric_value DECIMAL(18,2) NULL,
        threshold_value DECIMAL(18,2) NULL,
        acknowledged BIT NOT NULL CONSTRAINT DF_alerts_acknowledged DEFAULT 0,
        acknowledged_at DATETIME2(0) NULL,
        acknowledged_by VARCHAR(120) NULL,
        owner VARCHAR(120) NOT NULL CONSTRAINT DF_alerts_owner DEFAULT 'Unassigned',
        metadata NVARCHAR(MAX) NOT NULL CONSTRAINT DF_alerts_metadata DEFAULT N'{}',
        CONSTRAINT FK_alerts_servers FOREIGN KEY (server_id) REFERENCES dbo.servers(id)
    );

    CREATE INDEX IX_alerts_server_status_last_seen ON dbo.alerts(server_id, status, last_seen_at DESC);
    CREATE UNIQUE INDEX UX_alerts_active_dedupe ON dbo.alerts(server_id, dedupe_key) WHERE status = 'active';
END;
GO
