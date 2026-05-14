using System.Net.Http.Headers;
using System.Text;

namespace ServerMonitor.Web.Services;

public sealed class DashboardApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public DashboardApiClient(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public string ApiBaseUrl => (_configuration["Dashboard:ApiBaseUrl"] ?? "http://localhost:4000/api").TrimEnd('/');
    public string ServerName => NormalizeServerName(_configuration["Dashboard:ServerName"]);

    public async Task<HttpResponseMessage> SendAsync(
        HttpRequest incomingRequest,
        HttpMethod method,
        string? relativePath,
        string? contentType,
        string? requestBody,
        CancellationToken cancellationToken)
    {
        using var outboundRequest = new HttpRequestMessage(method, BuildRequestUri(incomingRequest, relativePath));
        outboundRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        if (!string.IsNullOrWhiteSpace(requestBody))
        {
            outboundRequest.Content = new StringContent(
                requestBody,
                Encoding.UTF8,
                string.IsNullOrWhiteSpace(contentType) ? "application/json" : contentType);
        }

        return await _httpClient.SendAsync(outboundRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private Uri BuildRequestUri(HttpRequest incomingRequest, string? relativePath)
    {
        var sanitizedPath = (relativePath ?? string.Empty).Trim('/');

        if (Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out var absoluteBaseUri))
        {
            return BuildAbsoluteUri(absoluteBaseUri, sanitizedPath, incomingRequest.QueryString);
        }

        return BuildRelativeUri(incomingRequest, ApiBaseUrl, sanitizedPath, incomingRequest.QueryString);
    }

    private static Uri BuildAbsoluteUri(Uri baseUri, string relativePath, QueryString queryString)
    {
        var combinedPath = string.IsNullOrWhiteSpace(relativePath)
            ? baseUri.ToString().TrimEnd('/')
            : $"{baseUri.ToString().TrimEnd('/')}/{relativePath}";

        var builder = new UriBuilder(combinedPath)
        {
            Query = queryString.HasValue ? queryString.Value![1..] : string.Empty
        };

        return builder.Uri;
    }

    private static Uri BuildRelativeUri(HttpRequest incomingRequest, string configuredBasePath, string relativePath, QueryString queryString)
    {
        var normalizedBasePath = NormalizeBasePath(configuredBasePath);
        var combinedPath = string.IsNullOrWhiteSpace(relativePath)
            ? normalizedBasePath
            : $"{normalizedBasePath}/{relativePath}";

        var builder = new UriBuilder(incomingRequest.Scheme, incomingRequest.Host.Host, incomingRequest.Host.Port ?? -1)
        {
            Path = combinedPath,
            Query = queryString.HasValue ? queryString.Value![1..] : string.Empty
        };

        return builder.Uri;
    }

    private static string NormalizeBasePath(string configuredBasePath)
    {
        var normalized = string.IsNullOrWhiteSpace(configuredBasePath) ? "/api" : configuredBasePath.Trim();

        if (normalized.StartsWith("~/", StringComparison.Ordinal))
        {
            normalized = normalized[1..];
        }

        if (!normalized.StartsWith("/", StringComparison.Ordinal))
        {
            normalized = $"/{normalized}";
        }

        return normalized.TrimEnd('/');
    }

    private static string NormalizeServerName(string? configuredServerName)
    {
        var value = configuredServerName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var absoluteUri) && !string.IsNullOrWhiteSpace(absoluteUri.Host))
        {
            return absoluteUri.Host;
        }

        if (Uri.TryCreate($"http://{value}", UriKind.Absolute, out var hostUri) && !string.IsNullOrWhiteSpace(hostUri.Host))
        {
            return hostUri.Host;
        }

        return value;
    }
}
