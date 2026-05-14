using Microsoft.AspNetCore.Mvc;
using ServerMonitor.Web.Models;
using ServerMonitor.Web.Services;

namespace ServerMonitor.Web.Controllers;

public sealed class HomeController : Controller
{
    private readonly DashboardApiClient _dashboardApiClient;

    public HomeController(DashboardApiClient dashboardApiClient)
    {
        _dashboardApiClient = dashboardApiClient;
    }

    public IActionResult Index()
    {
        var model = new DashboardPageViewModel
        {
            ServerName = string.Empty,
            ApiBaseUrl = ResolveBrowserApiBaseUrl()
        };

        return View(model);
    }

    private string ResolveBrowserApiBaseUrl()
    {
        var pathBase = Request.PathBase.Value?.TrimEnd('/') ?? string.Empty;
        if (pathBase.EndsWith("/web", StringComparison.OrdinalIgnoreCase))
        {
            return $"{pathBase[..^4]}/api/api";
        }

        return _dashboardApiClient.ApiBaseUrl;
    }
}
