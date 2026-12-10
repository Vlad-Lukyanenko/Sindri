using System.Security.Claims;
using DevOpsTools.Api;
using DevOpsTools.Api.Features.Admin;
using DevOpsTools.Api.Features.Alerts;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Backups;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Servers;
using DevOpsTools.Api.Features.Services;
using DevOpsTools.Api.Hubs;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sindri.Application;
using Sindri.Infrastructure;
using Sindri.Infrastructure.Security;

await using var app = await Program.BuildAsync(new WebApplicationOptions { Args = args });
await app.RunAsync();

public partial class Program
{
    internal static async Task<WebApplication> BuildAsync(
        WebApplicationOptions options,
        Action<WebApplicationBuilder>? configure = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var workingDir = options.ContentRootPath ?? Directory.GetCurrentDirectory();
        var repoCandidate = Path.GetFullPath(Path.Combine(workingDir, "..", ".."));
        var repoRoot = File.Exists(Path.Combine(repoCandidate, "api", "Sindri.sln")) ? repoCandidate : null;
        LoadDotEnvIfPresent(workingDir);
        LoadDotEnvIfPresent(Path.GetFullPath(Path.Combine(workingDir, "..")));
        if (repoRoot is not null)
        {
            LoadDotEnvIfPresent(repoRoot);
        }

        var builder = WebApplication.CreateBuilder(options);
        configure?.Invoke(builder);
        if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
        {
            builder.Host.UseDefaultServiceProvider(options =>
            {
                options.ValidateScopes = true;
                options.ValidateOnBuild = true;
            });
        }
        if (builder.Configuration["SINDRI_PUBLIC_URL"] is { Length: > 0 } publicUrl)
        {
            builder.Configuration["App:PublicBaseUrl"] = publicUrl;
        }

        var configuredDbPath = builder.Configuration["SINDRI_DB_PATH"]
            ?? builder.Configuration["Storage:DatabasePath"];

        var contentRoot = builder.Environment.ContentRootPath;
        var contentDataDir = Path.Combine(contentRoot, "data");
        var configuredDataDir = builder.Configuration["Storage:DataDirectory"];
        var dataDir = !string.IsNullOrWhiteSpace(configuredDataDir)
            ? Path.Combine(contentRoot, configuredDataDir)
            : repoRoot is not null && !HasExistingDatabase(contentDataDir)
                ? Path.Combine(repoRoot, "data")
                : contentDataDir;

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
            var defaultDbPath = Path.Combine(dataDir, "sindri.db");
            var legacyDbPath = Path.Combine(dataDir, "devopstools.db");
            dbPath = !File.Exists(defaultDbPath) && File.Exists(legacyDbPath) ? legacyDbPath : defaultDbPath;
        }

        var keysDir = Path.Combine(dataDir, "keys");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(keysDir);
        if (string.IsNullOrWhiteSpace(builder.Configuration["JWT_SECRET"]))
        {
            builder.Configuration["JWT_SECRET"] = StartupSecret.LoadOrCreate(dataDir);
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        var connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        builder.Services.AddInfrastructure(builder.Configuration, connectionString, keysDir);
        builder.Services.AddApplication();

        // Transport-owned dependencies (password hashing + ambient user context).
        builder.Services.AddSingleton<PasswordHasher<AppUser>>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IUserContext, HttpUserContext>();

        builder.Services.AddControllers().AddControllersAsServices();
        builder.Services.AddTransient<TerminalHub>();
        builder.Services.AddTransient<SshShellHub>();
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
                    OnValidatePrincipal = async ctx =>
                    {
                        if (!ctx.Principal.TryGetUserId(out var userId))
                        {
                            ctx.RejectPrincipal();
                            return;
                        }

                        var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                        var user = await db.Users
                            .AsNoTracking()
                            .FirstOrDefaultAsync(u => u.Id == userId, ctx.HttpContext.RequestAborted);

                        if (user is null || !user.IsEmailConfirmed)
                        {
                            ctx.RejectPrincipal();
                            return;
                        }

                        var expectedRole = string.Equals(user.Role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase)
                            ? UserRoles.Admin
                            : UserRoles.User;
                        var currentRole = ctx.Principal?.FindFirstValue(ClaimTypes.Role);
                        if (!string.Equals(currentRole, expectedRole, StringComparison.Ordinal))
                        {
                            var claims = new List<Claim>
                            {
                                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                                new(ClaimTypes.Email, user.Email),
                                new(ClaimTypes.Name, user.Email),
                                new(ClaimTypes.Role, expectedRole),
                                new("role", expectedRole)
                            };
                            ctx.ReplacePrincipal(new ClaimsPrincipal(
                                new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
                            ctx.ShouldRenew = true;
                        }
                    },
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

        configureServices?.Invoke(builder.Services);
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

            // Ensure the first existing user is promoted to Admin if no Admin exists yet,
            // apply ADMIN_EMAILS promotions, and bind any unassigned legacy resources to that Admin.
            var allUsers = await db.Users
                .OrderBy(u => u.CreatedAt)
                .ThenBy(u => u.Id)
                .ToListAsync();

            if (allUsers.Count > 0)
            {
                var changed = false;
                var configuredAdmins = AdminEmailConfig.GetConfiguredAdminEmails(app.Configuration);
                foreach (var u in allUsers)
                {
                    if (configuredAdmins.Contains(u.Email) && !string.Equals(u.Role, UserRoles.Admin, StringComparison.Ordinal))
                    {
                        u.Role = UserRoles.Admin;
                        changed = true;
                    }
                }

                if (!allUsers.Any(u => string.Equals(u.Role, UserRoles.Admin, StringComparison.Ordinal)))
                {
                    allUsers[0].Role = UserRoles.Admin;
                    changed = true;
                }

                if (changed)
                {
                    await db.SaveChangesAsync();
                }

                var firstAdmin = allUsers.First(u => string.Equals(u.Role, UserRoles.Admin, StringComparison.Ordinal));

                var unownedServers = await db.Servers
                    .Where(s => s.OwnerUserId == Guid.Empty)
                    .ToListAsync();
                foreach (var srv in unownedServers)
                {
                    srv.OwnerUserId = firstAdmin.Id;
                }

                var unownedLogs = await db.AuditLogs
                    .Where(a => a.OwnerUserId == Guid.Empty)
                    .ToListAsync();
                foreach (var log in unownedLogs)
                {
                    log.OwnerUserId = log.UserId is { } uid && allUsers.Any(u => u.Id == uid)
                        ? uid
                        : firstAdmin.Id;
                }

                var unownedAlertSettings = await db.AlertSettings
                    .Where(a => a.OwnerUserId == null)
                    .ToListAsync();
                if (unownedAlertSettings.Count > 0 && !await db.AlertSettings.AnyAsync(a => a.OwnerUserId == firstAdmin.Id))
                {
                    unownedAlertSettings[0].OwnerUserId = firstAdmin.Id;
                }

                if (db.ChangeTracker.HasChanges())
                {
                    await db.SaveChangesAsync();
                }
            }
        }

        // Non-blocking background warm-up of external host IP discovery for HostGuardService
        _ = app.Services.GetRequiredService<HostGuardService>().WarmUpAsync();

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

        return app;
    }

    private static bool HasExistingDatabase(string directory) =>
        File.Exists(Path.Combine(directory, "sindri.db")) ||
        File.Exists(Path.Combine(directory, "devopstools.db"));

    private static void LoadDotEnvIfPresent(string directory)
    {
        var envPath = Path.Combine(directory, ".env");
        if (!File.Exists(envPath))
        {
            return;
        }

        foreach (var rawLine in File.ReadAllLines(envPath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line["export ".Length..].Trim();
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            var val = line[(eqIdx + 1)..].Trim();
            if (val.Length >= 2 && ((val[0] == '"' && val[^1] == '"') || (val[0] == '\'' && val[^1] == '\'')))
            {
                val = val[1..^1];
            }

            if (!string.IsNullOrEmpty(key) && Environment.GetEnvironmentVariable(key) is null)
            {
                Environment.SetEnvironmentVariable(key, val);
            }
        }
    }
}
