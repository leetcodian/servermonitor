# Implementation Notes

## Recommended Stack

- Collector: ASP.NET Core Worker Service + PowerShell remoting
- API: ASP.NET Core Web API
- Database: PostgreSQL
- Dashboard: ASP.NET Core MVC + Chart.js
- Scheduler: Background worker loop every 60 seconds inside a Windows service

## Key Behaviors

- CPU alert threshold: `> 90%`
- Memory alert threshold: `> 85%`
- Disk alert threshold: `> 90%`
- Large file threshold: configurable, default `500 MB`
- Stale file threshold: configurable, default `90 days`
- File scans: default every `15` metric cycles

## Planned Later Enhancements

- Email and Slack notifications
- Alert acknowledgement APIs
- Authentication and RBAC
- Multi-server filtering in dashboard
- Windows Event Log ingestion
