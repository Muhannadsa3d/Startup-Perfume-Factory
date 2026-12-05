using Microsoft.EntityFrameworkCore;
using PerfumeFactory.Data;
using PerfumeFactory.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddProvider(new PerfumeFactory.Api.Infrastructure.FileLoggerProvider(Path.Combine(builder.Environment.ContentRootPath, "logs")));

// Production safety: the database connection must come from the host (environment variable or appsettings on the server),
// never from a file that ships in the ZIP. Fail with a clear message instead of a confusing SQL error.
var isProd = builder.Environment.IsProduction();
var forceHttps = isProd && builder.Configuration.GetValue("Security:ForceHttps", true);
if (isProd && string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Default")))
    throw new InvalidOperationException("ConnectionStrings__Default is not set. Set it in the hosting control panel (Environment variables), then restart the app.");

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddHttpContextAccessor();
builder.Services.AddControllers(o => o.Filters.Add<PerfumeFactory.Api.Infrastructure.ApiExceptionFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddBusinessServices();
builder.Services.AddHttpClient<PerfumeFactory.Business.Services.RateService>(c =>
{
    c.Timeout = TimeSpan.FromSeconds(10);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("Oudia/1.0");
});
builder.Services.AddOwnerAuthentication(forceHttps);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

if (forceHttps) builder.Services.AddHostedHttps();

var app = builder.Build();

// Warm-up: on start, ask the rate source once for the base currency and write the outcome to the app log.
// This is what shows whether the deployed host itself can reach the source, and it means the first page load does not wait for it.
using (var scope = app.Services.CreateScope())
{
    var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Rates");
    try
    {
        var svc = scope.ServiceProvider.GetRequiredService<PerfumeFactory.Business.Services.RateService>();
        var table = await svc.GetAsync("AED", true);
        log.LogInformation("rate source OK: {Source} {Date} {Count} codes stale={Stale}", table.Source, table.Date, table.Rates.Count, table.Stale);
    }
    catch (Exception ex)
    {
        log.LogError(ex, "rate source FAILED at startup: {Reason}", scope.ServiceProvider.GetRequiredService<PerfumeFactory.Business.Services.RateService>().LastError ?? ex.Message);
    }
}

if (forceHttps) app.UseHostedHttps();
app.UseSecurityHeaders();
app.UseDefaultFiles();
app.UseStaticFiles();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();
