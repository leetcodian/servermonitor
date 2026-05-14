# Server Monitoring and Health Check Application

Windows-focused monitoring stack for application servers such as `wmsdemo11.miebach.in:65230`.

## Stack

- Collector: ASP.NET Core Worker Service
- API: ASP.NET Core Web API
- Dashboard: ASP.NET Core MVC
- Database: SQL Server

## Components

- `collector-dotnet/`: Worker service for local or remote Windows collection
- `api-dotnet/`: Backend API for dashboard and reports
- `web-dotnet/`: MVC dashboard
- `database/`: SQL Server schema
- `docs/`: Architecture and operating notes

## Quick Start

1. Create SQL Server database `servers` and run `database/schema-sqlserver.sql`.
2. Configure `collector-dotnet/appsettings.json`.
3. Configure `api-dotnet/appsettings.json`.
4. Configure `web-dotnet/appsettings.json`.
5. Start the API, worker, and MVC dashboard with `dotnet run` or through the solution file.

## Scheduling

- Run the worker continuously as a Windows service with NSSM, WinSW, or native Windows service hosting.
- Sampling interval defaults to 60 seconds.
- Heavy file scans are configurable and default to every 15 cycles.
