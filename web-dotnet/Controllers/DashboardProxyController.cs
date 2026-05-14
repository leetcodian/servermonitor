using Microsoft.AspNetCore.Mvc;
using ServerMonitor.Web.Services;

namespace ServerMonitor.Web.Controllers;

[ApiController]
[Route("dashboard-api")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DashboardProxyController : ControllerBase
{
    private readonly DashboardApiClient _dashboardApiClient;

    public DashboardProxyController(DashboardApiClient dashboardApiClient)
    {
        _dashboardApiClient = dashboardApiClient;
    }

    [HttpGet("{**relativePath}")]
    public Task<IActionResult> Get(string? relativePath, CancellationToken cancellationToken)
        => ProxyAsync(HttpMethod.Get, relativePath, cancellationToken);

    [HttpPost("{**relativePath}")]
    public Task<IActionResult> Post(string? relativePath, CancellationToken cancellationToken)
        => ProxyAsync(HttpMethod.Post, relativePath, cancellationToken);

    private async Task<IActionResult> ProxyAsync(HttpMethod method, string? relativePath, CancellationToken cancellationToken)
    {
        try
        {
            string? requestBody = null;

            if (Request.ContentLength.GetValueOrDefault() > 0)
            {
                using var reader = new StreamReader(Request.Body);
                requestBody = await reader.ReadToEndAsync(cancellationToken);
            }

            using var response = await _dashboardApiClient.SendAsync(
                Request,
                method,
                relativePath,
                Request.ContentType,
                requestBody,
                cancellationToken);

            var payload = await response.Content.ReadAsStringAsync(cancellationToken);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";

            return new ContentResult
            {
                Content = payload,
                ContentType = contentType,
                StatusCode = (int)response.StatusCode
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                error = "Dashboard API proxy failed",
                detail = ex.Message,
                configuredApiBaseUrl = _dashboardApiClient.ApiBaseUrl
            });
        }
    }
}
