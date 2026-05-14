# ASP.NET Core Web Dashboard

ASP.NET Core MVC dashboard.

## Notes

- Uses Razor views plus vanilla JavaScript and Chart.js.
- Browser requests flow through the MVC app at `~/dashboard-api/*`, so publish deployments avoid client-side CORS and path-base issues.
- `Dashboard:ApiBaseUrl` can point to an absolute API URL or a same-host relative path such as `/servermonitor/api/api`.
- Covers the main monitoring dashboard path and can be extended with additional reporting screens.
