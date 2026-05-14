alter table servers
  add column if not exists region varchar(120) default 'Unknown';

update servers
set region = 'Unknown'
where region is null or trim(region) = '';

alter table metric_snapshots
  add column if not exists load_avg_1m numeric(8,2) default 0,
  add column if not exists load_avg_5m numeric(8,2) default 0,
  add column if not exists load_avg_15m numeric(8,2) default 0,
  add column if not exists cpu_cores integer default 0,
  add column if not exists os_platform varchar(120),
  add column if not exists os_release varchar(120),
  add column if not exists os_arch varchar(50),
  add column if not exists host_name varchar(255),
  add column if not exists primary_ip varchar(64),
  add column if not exists region varchar(120),
  add column if not exists cpu_temperature_c numeric(6,2),
  add column if not exists fan_speed_rpm numeric(12,2),
  add column if not exists power_usage_watts numeric(12,2);

alter table network_usage_snapshots
  add column if not exists inbound_mbps numeric(12,2) default 0,
  add column if not exists outbound_mbps numeric(12,2) default 0,
  add column if not exists packet_loss_percent numeric(7,4) default 0,
  add column if not exists network_errors bigint default 0,
  add column if not exists active_connections integer default 0;

create table if not exists disk_io_snapshots (
  id bigserial primary key,
  snapshot_id bigint not null references metric_snapshots(id) on delete cascade,
  read_mb_per_sec numeric(12,2) not null default 0,
  write_mb_per_sec numeric(12,2) not null default 0,
  iops numeric(12,2) not null default 0,
  latency_ms numeric(12,2),
  queue_length numeric(12,2)
);

alter table process_snapshots
  add column if not exists memory_percent numeric(7,3) default 0,
  add column if not exists thread_count integer default 0;

create table if not exists service_snapshots (
  id bigserial primary key,
  snapshot_id bigint not null references metric_snapshots(id) on delete cascade,
  service_name varchar(255) not null,
  display_name varchar(255) not null,
  status varchar(50) not null,
  start_mode varchar(50),
  running boolean not null default false
);

create index if not exists idx_service_snapshots_snapshot on service_snapshots(snapshot_id);

alter table alerts
  add column if not exists acknowledged_at timestamptz,
  add column if not exists acknowledged_by varchar(120),
  add column if not exists owner varchar(120) default 'Unassigned';

update alerts
set owner = coalesce(nullif(owner, ''), metadata->>'owner', 'Unassigned')
where owner is null or owner = '';
