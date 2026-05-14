using ServerMonitor.Api.Infrastructure;
using ServerMonitor.Api.Options;
using ServerMonitor.Api.Services;

var contentRoot = ResolveContentRoot();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot
});
var port = builder.Configuration.GetSection(MonitoringOptions.SectionName).GetValue<int?>("Port") ?? 4000;

builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder.Services.Configure<MonitoringOptions>(builder.Configuration.GetSection(MonitoringOptions.SectionName));
builder.Services.AddSingleton<SqlConnectionFactory>();
builder.Services.AddScoped<MonitoringService>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseExceptionHandler(handler =>
{
    handler.Run(async context =>
    {
        var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
        context.Response.StatusCode = 500;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            error = exception?.Message,
            detail = exception?.InnerException?.Message
        });
    });
});

app.UseCors();
app.MapGet("/", () => Results.Ok(new { service = "servermonitor-api", status = "ok" }));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapControllers();

app.Run();

static string ResolveContentRoot()
{
    var current = AppContext.BaseDirectory;
    var projectRoot = Path.GetFullPath(Path.Combine(current, "..", "..", ".."));

    return File.Exists(Path.Combine(projectRoot, "appsettings.json"))
        ? projectRoot
        : current;
}
