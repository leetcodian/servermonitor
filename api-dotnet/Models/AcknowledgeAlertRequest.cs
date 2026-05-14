namespace ServerMonitor.Api.Models;

public sealed class AcknowledgeAlertRequest
{
    public string? ServerName { get; set; }
    public string? DedupeKey { get; set; }
    public string? Owner { get; set; }
    public string? AcknowledgedBy { get; set; }
}
