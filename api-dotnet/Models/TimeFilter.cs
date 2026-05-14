namespace ServerMonitor.Api.Models;

public sealed record TimeFilter(string? AsOf, string? From, string? To);
