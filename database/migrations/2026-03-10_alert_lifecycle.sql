drop index if exists idx_alerts_active_dedupe;

alter table alerts
  add column if not exists first_seen_at timestamptz default now(),
  add column if not exists last_seen_at timestamptz default now(),
  add column if not exists resolved_at timestamptz,
  add column if not exists dedupe_key varchar(255),
  add column if not exists status varchar(20) default 'active';

update alerts
set
  first_seen_at = coalesce(first_seen_at, created_at, now()),
  last_seen_at = coalesce(last_seen_at, created_at, now()),
  status = coalesce(status, 'resolved'),
  dedupe_key = coalesce(
    dedupe_key,
    alert_type || ':' || coalesce(
      metadata->>'processName',
      metadata->>'mountPoint',
      metadata->>'folderPath',
      metadata->>'filePath',
      message
    )
  )
where first_seen_at is null
   or last_seen_at is null
   or status is null
   or dedupe_key is null;

alter table alerts alter column first_seen_at set default now();
alter table alerts alter column last_seen_at set default now();
alter table alerts alter column status set default 'active';

create index if not exists idx_alerts_server_status_last_seen
  on alerts(server_id, status, last_seen_at desc);

with ranked as (
  select
    id,
    row_number() over (
      partition by server_id, dedupe_key
      order by last_seen_at desc, created_at desc, id desc
    ) as rn
  from alerts
  where status = 'active' and dedupe_key is not null
)
update alerts a
set
  status = 'resolved',
  resolved_at = coalesce(a.resolved_at, now())
from ranked r
where a.id = r.id and r.rn > 1;

create unique index if not exists idx_alerts_active_dedupe
  on alerts(server_id, dedupe_key)
  where status = 'active';
