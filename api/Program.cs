using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Alerts;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Servers;
using DevOpsTools.Api.Features.Services;
using DevOpsTools.Api.Hubs;
using DevOpsTools.Api.Infrastructure.Email;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var configuredDbPath = builder.Configuration["SINDRI_DB_PATH"]
    ?? builder.Configuration["Storage:DatabasePath"];

var dataDir = Path.Combine(
    builder.Environment.ContentRootPath,
    builder.Configuration["Storage:DataDirectory"] ?? "data");

string dbPath;
if (!string.IsNullOrWhiteSpace(configuredDbPath))
{
    dbPath = Path.IsPathRooted(configuredDbPath)
        ? configuredDbPath
        : Path.Combine(builder.Environment.ContentRootPath, configuredDbPath);
    var dbDir = Path.GetDirectoryName(dbPath);
    if (!string.IsNullOrWhiteSpace(dbDir))
    {
        dataDir = dbDir;
    }
}
else
{
    dbPath = Path.Combine(dataDir, "devopstools.db");
}

var keysDir = Path.Combine(dataDir, "keys");
Directory.CreateDirectory(dataDir);
Directory.CreateDirectory(keysDir);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysDir))
    .SetApplicationName("DevOpsTools");

builder.Services.AddSingleton<SecretProtector>();
builder.Services.AddSingleton<PasswordHasher<AppUser>>();
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection(SmtpOptions.SectionName));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<SshClientService>();
builder.Services.AddSingleton<DockerCommandService>();
builder.Services.AddScoped<ServerSyncService>();
builder.Services.AddScoped<ServerSetupService>();
builder.Services.AddScoped<ServerProvisioningService>();
builder.Services.AddSingleton<IServiceLinkProvider, PostgresServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, MySqlServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, MsSqlServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, MongoDbServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, RedisServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, RabbitMqServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, MinioServiceLinkProvider>();
builder.Services.AddSingleton<IServiceLinkProvider, SeqServiceLinkProvider>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();
builder.Services.AddHttpClient<DnsVerificationService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
}).ConfigurePrimaryHttpMessageHandler(DnsVerificationService.CreateHandler);
builder.Services.AddHttpClient(nameof(AppImageRegistry), client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<TelegramNotificationService>();
builder.Services.AddSingleton<MonitoringControlService>();
builder.Services.AddHostedService<ServerMonitoringBackgroundService>();
builder.Services.AddSingleton<AppDeploymentLock>();
builder.Services.AddScoped<GitAppDeployment>();
builder.Services.AddHostedService<AppDeploymentWorker>();
builder.Services.AddScoped<AppUpdateService>();
builder.Services.AddHostedService<AppUpdateBackgroundService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddControllers();
builder.Services.AddSignalR();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "sindri.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            OnRedirectToLogin = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            },
            OnRedirectToAccessDenied = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // Baseline pre-existing EnsureCreated() SQLite DBs once so MigrateAsync() succeeds without data loss
    var firstMigration = db.Database.GetMigrations().FirstOrDefault();
    if (firstMigration is not null)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }

        static async Task<bool> TableExistsAsync(System.Data.Common.DbConnection c, string tableName)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            var p = cmd.CreateParameter();
            p.ParameterName = "$name";
            p.Value = tableName;
            cmd.Parameters.Add(p);
            return await cmd.ExecuteScalarAsync() is not null;
        }

        var hasServers = await TableExistsAsync(conn, "Servers");
        var hasHistory = await TableExistsAsync(conn, "__EFMigrationsHistory");
        if (hasServers && !hasHistory)
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ({0}, {1});""",
                firstMigration,
                "10.0.0");
        }
    }

    await db.Database.MigrateAsync();
}

var staticFileContentTypeProvider = new FileExtensionContentTypeProvider();
staticFileContentTypeProvider.Mappings[".webmanifest"] = "application/manifest+json";

app.UseForwardedHeaders();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = staticFileContentTypeProvider,
    OnPrepareResponse = ctx =>
    {
        var path = ctx.Context.Request.Path.Value;
        if (string.Equals(path, "/sw.js", StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, "/manifest.webmanifest", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        }
    }
});
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
var bootId = Guid.NewGuid().ToString("N");
app.MapGet("/health", () => Results.Ok(new { status = "ok", bootId }));
app.MapControllers();
app.MapHub<TerminalHub>("/hubs/terminal");
app.MapHub<SshShellHub>("/hubs/shell");
app.MapFallbackToFile("index.html");

app.Run();
