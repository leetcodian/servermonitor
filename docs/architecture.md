# Architecture

## Target Topology

1. Collector can run locally on the target Windows server or remotely from a central Windows machine using PowerShell remoting.
2. The agent samples CPU, memory, disk, network, uptime, and process data every minute.
3. The agent performs heavier folder and file scans on a configurable cycle and writes all results into PostgreSQL.
4. ASP.NET Core API serves dashboard data, alerts, and report summaries.
5. ASP.NET Core MVC dashboard consumes API endpoints and visualizes health state and trends.

## Component Responsibilities

### Server

- Windows Server or Windows 10 application host
- Runs monitored workloads and folders such as `C:\Logs` and `C:\DatabaseBackups`

### Monitoring Agent

- ASP.NET Core Worker running as a Windows service or scheduled process
- Uses .NET runtime APIs, performance counters, and PowerShell integration for metrics
- Uses PowerShell `Invoke-Command` for remote Windows collection
- Uses filesystem APIs for local scans and PowerShell for remote scans
- Generates threshold-based alerts before notification integrations are added

### Data Collector

- Embedded in the agent
- Pushes metric snapshots into PostgreSQL
- Tracks CPU average and peak locally over the rolling window
- Detects uptime resets and missing critical processes

### Metrics Database

- PostgreSQL stores current and historical metrics
- DBeaver can be used for inspection and ad hoc SQL analysis

### Backend API

- ASP.NET Core Web API reads normalized metrics and exposes dashboard/report endpoints

### Dashboard

- Razor-based MVC UI for health overview, time-series charts, folder usage, largest files, and alerts

### Report Generator

- API summary endpoints support daily, weekly, and monthly reports
- Can later be extended into PDF or email generation jobs

## Deployment Notes

- Run the collector as a Windows service with NSSM or WinSW.
- Start with one monitored server, then extend `servers` for multiple hosts.
