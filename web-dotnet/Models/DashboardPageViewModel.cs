namespace ServerMonitor.Web.Models;

public sealed class DashboardPageViewModel
{
    public string ServerName { get; set; } = string.Empty;
    public string ApiBaseUrl { get; set; } = string.Empty;
}
