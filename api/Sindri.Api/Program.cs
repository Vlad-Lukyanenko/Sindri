using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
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
using DevOpsTools.Api.Middleware;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using System.IO.Compression;
using Sindri.Application;
using Sindri.Infrastructure;
using Sindri.Infrastructure.Security;

await using var app = await Program.BuildAsync(new WebApplicationOptions { Args = args });
if (Program.TryParseResetTwoFactorArg(args, out var resetEmail, out var argError))
{
    Environment.ExitCode = argError is not null
        ? Program.WriteCliError(argError)
        : await Program.RunResetTwoFactorAsync(app, resetEmail!);
    return;
}
await app.RunAsync();

public partial class Program
{
    internal static bool TryParseResetTwoFactorArg(string[] args, out string? email, out string? error)
    {
        email = null;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--reset-2fa", StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    error = "Usage: --reset-2fa <email>";
                    return true;
                }

                email = args[i + 1].Trim();
                return true;
            }

            if (arg.StartsWith("--reset-2fa=", StringComparison.Ordinal))
            {
                var value = arg["--reset-2fa=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    error = "Usage: --reset-2fa <email>";
                    return true;
                }

                email = value;
                return true;
            }
        }

        return false;
    }

    internal static int WriteCliError(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    internal static async Task<int> RunResetTwoFactorAsync(WebApplication app, string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        var handler = scope.ServiceProvider.GetRequiredService<ResetTwoFactorHandler>();

        var reset = await handler.ExecuteAsync(email, CancellationToken.None);
        if (!reset)
        {
            logger.LogWarning("Emergency 2FA reset requested for unknown email {Email}.", email);
            Console.Error.WriteLine($"No user found with email '{email}'.");
            return 1;
        }

        logger.LogInformation("Emergency 2FA reset completed for {Email}.", email);
        Console.WriteLine($"Two-factor authentication has been reset for {email}.");
        return 0;
    }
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

        var contentRoot = builder.Environment.ContentRootPath;
        var contentDataDir = Path.Combine(contentRoot, "data");
        var configuredDataDir = builder.Configuration["Storage:DataDirectory"];
        var dataDir = !string.IsNullOrWhiteSpace(configuredDataDir)
            ? Path.Combine(contentRoot, configuredDataDir)
            : repoRoot is not null
                ? Path.Combine(repoRoot, "data")
                : contentDataDir;

        var keysDir = Path.Combine(dataDir, "keys");
        Directory.CreateDirectory(dataDir);
        PrivateFileSystemXmlRepository.EnsureDirectoryAndKeyPermissions(keysDir);
        if (string.IsNullOrWhiteSpace(builder.Configuration["JWT_SECRET"]))
        {
            builder.Configuration["JWT_SECRET"] = StartupSecret.LoadOrCreate(dataDir);
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.ForwardLimit = builder.Configuration.GetValue("ForwardedHeaders:ForwardLimit", 2);

            if (builder.Configuration.GetValue("ForwardedHeaders:TrustPrivateProxies", true))
            {
                foreach (var cidr in new[]
                {
                    "10.0.0.0/8",
                    "172.16.0.0/12",
                    "192.168.0.0/16",
                    "100.64.0.0/10",
                    "fc00::/7",
                    "::ffff:127.0.0.0/104",
                    "::ffff:10.0.0.0/104",
                    "::ffff:172.16.0.0/108",
                    "::ffff:192.168.0.0/112",
                    "::ffff:100.64.0.0/106"
                })
                {
                    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
                }
            }

            var rawNetworks = builder.Configuration["ForwardedHeaders:KnownNetworks"];
            if (!string.IsNullOrWhiteSpace(rawNetworks))
            {
                foreach (var part in rawNetworks.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (System.Net.IPNetwork.TryParse(part, out var network))
                    {
                        options.KnownIPNetworks.Add(network);
                    }
                }
            }

            var rawProxies = builder.Configuration["ForwardedHeaders:KnownProxies"];
            if (!string.IsNullOrWhiteSpace(rawProxies))
            {
                foreach (var part in rawProxies.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (IPAddress.TryParse(part, out var proxyIp))
                    {
                        options.KnownProxies.Add(proxyIp);
                    }
                }
            }
        });

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=sindri;Username=sindri;Password=sindri";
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

        // Compress JSON API responses and static frontend assets (Brotli preferred, Gzip fallback)
        // to cut transfer size and latency for the self-hosted panel on low-bandwidth links.
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
            [
                "application/json",
                "text/json",
                "application/javascript",
                "text/javascript",
                "application/manifest+json"
            ]);
        });
        builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
        builder.Services.Configure<GzipCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);

        var cookieSecurePolicy = ResolveCookieSecurePolicy(builder.Configuration);

        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "sindri.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        var authPermitLimit = Math.Max(1, builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (ctx, ct) =>
            {
                ctx.HttpContext.Response.ContentType = "application/json";
                await ctx.HttpContext.Response.WriteAsJsonAsync(
                    new { error = "Too many requests. Please try again later." },
                    ct);
            };

            options.AddPolicy("auth-strict", httpContext =>
            {
                var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = authPermitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "sindri.auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = cookieSecurePolicy;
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

                        if (user is null || !user.IsEmailConfirmed || !user.IsActive)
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
        builder.Services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });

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

            // Apply EF Core migrations against the real PostgreSQL database only.
            // When the application starts against a fresh PostgreSQL server this
            // provisions the full schema. Tests swap in the in-memory provider,
            // which has no migrations, so we provision its schema with EnsureCreated
            // instead and never call MigrateAsync() on it.
            if (db.Database.IsRelational())
            {
                await db.Database.MigrateAsync();
            }
            else
            {
                await db.Database.EnsureCreatedAsync();
            }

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
        app.UseResponseCompression();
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
        app.UseRateLimiter();
        app.UseMiddleware<CsrfProtectionMiddleware>();
        app.UseMiddleware<SignalROriginMiddleware>();
        var bootId = Guid.NewGuid().ToString("N");
        app.MapGet("/health", () => Results.Ok(new { status = "ok", bootId })).AllowAnonymous();
        app.MapControllers();
        app.MapHub<TerminalHub>("/hubs/terminal");
        app.MapHub<SshShellHub>("/hubs/shell");
        app.MapFallbackToFile("index.html").AllowAnonymous();

        return app;
    }

    private static CookieSecurePolicy ResolveCookieSecurePolicy(IConfiguration configuration)
    {
        var explicitSetting = configuration.GetValue<bool?>("Auth:RequireSecureCookie")
            ?? configuration.GetValue<bool?>("SINDRI_REQUIRE_SECURE_COOKIE");
        if (explicitSetting.HasValue)
        {
            return explicitSetting.Value ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        }

        var publicUrl = configuration["App:PublicBaseUrl"] ?? configuration["SINDRI_PUBLIC_URL"];
        if (!string.IsNullOrWhiteSpace(publicUrl)
            && Uri.TryCreate(publicUrl.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return CookieSecurePolicy.Always;
        }

        return CookieSecurePolicy.SameAsRequest;
    }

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
