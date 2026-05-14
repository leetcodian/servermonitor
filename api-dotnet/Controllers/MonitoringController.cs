using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ServerMonitor.Api.Models;
using ServerMonitor.Api.Options;
using ServerMonitor.Api.Services;

namespace ServerMonitor.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class MonitoringController : ControllerBase
{
    private readonly MonitoringService _monitoringService;
    private readonly MonitoringOptions _options;

    public MonitoringController(MonitoringService monitoringService, IOptions<MonitoringOptions> options)
    {
        _monitoringService = monitoringService;
        _options = options.Value;
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview([FromQuery] string? serverName, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetOverviewAsync(ServerNameFrom(serverName), TimeFilterFrom(asOf, from, to)) ?? new { });

    [HttpGet("timeseries")]
    public async Task<IActionResult> Timeseries(
        [FromQuery] string? serverName,
        [FromQuery] string? period,
        [FromQuery] int? hours,
        [FromQuery] int? windowMinutes,
        [FromQuery] string? asOf,
        [FromQuery] string? from,
        [FromQuery] string? to)
        => Ok(await _monitoringService.GetTimeseriesAsync(
            ServerNameFrom(serverName),
            period ?? "daily",
            hours ?? 24,
            TimeFilterFrom(asOf, from, to),
            windowMinutes));

    [HttpGet("processes/top")]
    public async Task<IActionResult> TopProcesses([FromQuery] string? serverName, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetTopProcessesAsync(ServerNameFrom(serverName), TimeFilterFrom(asOf, from, to)));

    [HttpGet("files/largest")]
    public async Task<IActionResult> LargestFiles([FromQuery] string? serverName, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetLargestFilesAsync(ServerNameFrom(serverName), TimeFilterFrom(asOf, from, to)));

    [HttpGet("folders/largest")]
    public async Task<IActionResult> LargestFolders([FromQuery] string? serverName, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetLargestFoldersAsync(ServerNameFrom(serverName), TimeFilterFrom(asOf, from, to)));

    [HttpGet("services/health")]
    public async Task<IActionResult> Services([FromQuery] string? serverName, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetServiceHealthAsync(ServerNameFrom(serverName), TimeFilterFrom(asOf, from, to)));

    [HttpGet("alerts")]
    public async Task<IActionResult> Alerts([FromQuery] string? serverName, [FromQuery] int? limit, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetAlertsAsync(ServerNameFrom(serverName), limit ?? 10, TimeFilterFrom(asOf, from, to)));

    [HttpGet("alerts/resolved")]
    public async Task<IActionResult> ResolvedAlerts([FromQuery] string? serverName, [FromQuery] int? limit, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetResolvedAlertsAsync(ServerNameFrom(serverName), limit ?? 10, TimeFilterFrom(asOf, from, to)));

    [HttpGet("events/timeline")]
    public async Task<IActionResult> Timeline([FromQuery] string? serverName, [FromQuery] int? limit, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetEventTimelineAsync(ServerNameFrom(serverName), limit ?? 30, TimeFilterFrom(asOf, from, to)));

    [HttpPost("alerts/acknowledge")]
    public async Task<IActionResult> Acknowledge([FromBody] AcknowledgeAlertRequest request)
    {
        var dedupeKey = request.DedupeKey?.Trim();
        if (string.IsNullOrWhiteSpace(dedupeKey))
        {
            return BadRequest(new { error = "dedupeKey is required" });
        }

        var result = await _monitoringService.AcknowledgeAlertAsync(
            ServerNameFrom(request.ServerName),
            dedupeKey,
            request.Owner ?? string.Empty,
            string.IsNullOrWhiteSpace(request.AcknowledgedBy) ? "dashboard" : request.AcknowledgedBy.Trim());

        return result is null ? NotFound(new { error = "Active alert not found" }) : Ok(result);
    }

    [HttpGet("reports/summary")]
    public async Task<IActionResult> Report([FromQuery] string? serverName, [FromQuery] string? period, [FromQuery] string? asOf, [FromQuery] string? from, [FromQuery] string? to)
        => Ok(await _monitoringService.GetReportSummaryAsync(ServerNameFrom(serverName), period ?? "monthly", TimeFilterFrom(asOf, from, to)));

    private string ServerNameFrom(string? serverName)
        => string.IsNullOrWhiteSpace(serverName) ? _options.ServerName : serverName.Trim();

    private static TimeFilter TimeFilterFrom(string? asOf, string? from, string? to)
        => new(
            string.IsNullOrWhiteSpace(asOf) ? null : asOf.Trim(),
            string.IsNullOrWhiteSpace(from) ? null : from.Trim(),
            string.IsNullOrWhiteSpace(to) ? null : to.Trim());
}
