using Sortarr.Web.Components;
using Microsoft.EntityFrameworkCore;
using Serilog;
using Sortarr.Web.Data;
using Sortarr.Web;


// Configure Serilog
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console()
    .CreateLogger();

if (TimeZoneInfo.Local.Equals(TimeZoneInfo.Utc))
{
    Log.Warning("The application is running in UTC timezone. Please ensure the server timezone is correctly set to avoid time-related issues.");
}


var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Configuration["Media:Path"] ??= Path.GetFullPath(
    Path.Combine(builder.Environment.ContentRootPath, "../media"));

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "../data", "index.db");
Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
var connectionString = $"Data Source={dbPath}";

builder.Services.AddDbContextFactory<SortarrContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddScoped<MediaFileScanner>();
builder.Services.AddSingleton<MediaJobExecutionControl>();
builder.Services.AddHostedService<MediaJobWorker>();

var app = builder.Build();

// Ensure database is created and migrations are applied
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SortarrContext>();
    await db.Database.MigrateAsync();
}


// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();