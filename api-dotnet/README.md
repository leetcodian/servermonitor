# ASP.NET Core API

ASP.NET Core Web API for monitoring data and reporting.

## Scope

- Exposes `GET /health` and `/api/*` routes for the MVC dashboard
- Uses SQL Server with `Microsoft.Data.SqlClient` and `Dapper`

## Run

1. Install the .NET 8 SDK.
2. Open `appsettings.json` and set the database values under `Monitoring:Database`.
3. From `server-report/api-dotnet/`, run `dotnet run`.

Default URL is `http://localhost:4000`.
