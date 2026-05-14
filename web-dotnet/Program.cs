using ServerMonitor.Web.Services;

var contentRoot = ResolveContentRoot();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
    WebRootPath = Path.Combine(contentRoot, "wwwroot")
});

builder.Services.AddControllersWithViews();
builder.Services.AddHttpClient<DashboardApiClient>();

var app = builder.Build();
var pathBase = builder.Configuration["Dashboard:PathBase"];

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
}

if (!string.IsNullOrWhiteSpace(pathBase))
{
    app.UsePathBase(pathBase);
}

app.UseStaticFiles();
app.UseRouting();

app.MapControllers();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

static string ResolveContentRoot()
{
    var current = AppContext.BaseDirectory;
    var projectRoot = Path.GetFullPath(Path.Combine(current, "..", "..", ".."));

    return Directory.Exists(Path.Combine(projectRoot, "wwwroot"))
        ? projectRoot
        : current;
}
