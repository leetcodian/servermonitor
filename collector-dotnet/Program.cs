using ServerMonitor.Worker.Options;
using ServerMonitor.Worker.Services;

var contentRoot = ResolveContentRoot();
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = contentRoot
});

builder.Services.Configure<CollectorOptions>(builder.Configuration.GetSection(CollectorOptions.SectionName));
builder.Services.AddSingleton<SqlConnectionFactory>();
builder.Services.AddSingleton<MonitoringRepository>();
builder.Services.AddSingleton<MonitoringCollector>();
builder.Services.AddSingleton<FileScanService>();
builder.Services.AddSingleton<AlertBuilder>();
builder.Services.AddHostedService<CollectorWorker>();

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "ServerMonitor Collector";
});

var host = builder.Build();
host.Run();

static string ResolveContentRoot()
{
    var current = AppContext.BaseDirectory;
    var projectRoot = Path.GetFullPath(Path.Combine(current, "..", "..", ".."));

    return File.Exists(Path.Combine(projectRoot, "appsettings.json"))
        ? projectRoot
        : current;
}
