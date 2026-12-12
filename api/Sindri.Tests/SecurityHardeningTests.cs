using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sindri.Application.Common;
using Sindri.Application.Features.Backups;
using Sindri.Core.Entities;
using Sindri.Core.Enums;
using Sindri.Core.Models;
using Sindri.Infrastructure.Backups;
using Sindri.Infrastructure.Docker;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Tests;

public sealed class SecurityHardeningTests
{
    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("192.168.1.10")]
    [InlineData("172.16.0.5")]
    [InlineData("172.31.255.254")]
    [InlineData("100.64.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456:789a::1")]
    [InlineData("fe80::1")]
    [InlineData("::ffff:192.168.1.1")]
    [InlineData("64:ff9b::10.0.0.1")]
    [InlineData("2002:0a00:0001::1")]
    [InlineData("host.docker.internal")]
    [InlineData("localhost")]
    public async Task HostGuardBlocksPrivateInternalAndMetadataTargetsForNonAdmin(string host)
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        var guard = panel.Services.GetRequiredService<HostGuardService>();

        await Assert.ThrowsAsync<HostGuardException>(() =>
            guard.ResolveAndValidateHostAsync(host, isAdmin: false));
    }

    [Fact]
    public async Task HostGuardAllowsPublicTestNetForUsersAndPrivateIpsForAdmins()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        var guard = panel.Services.GetRequiredService<HostGuardService>();

        var resolved = await guard.ResolveAndValidateHostAsync("192.0.2.10", isAdmin: false);
        Assert.Equal(IPAddress.Parse("192.0.2.10"), resolved);

        var adminResolved = await guard.ResolveAndValidateHostAsync("192.168.1.10", isAdmin: true);
        Assert.Null(adminResolved);
    }

    [Fact]
    public async Task DataProtectionKeyRingUsesPrivateUnixPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await using var panel = new TestPanel();
        await panel.StartAsync();

        var protector = panel.Services.GetRequiredService<SecretProtector>();
        var protectedValue = protector.Protect("secret-payload");
        Assert.Equal("secret-payload", protector.Unprotect(protectedValue));

        var keysDir = Path.Combine(panel.DataPath, "keys");
        var dirMode = File.GetUnixFileMode(keysDir);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, dirMode);

        var keyFiles = Directory.GetFiles(keysDir, "*.xml");
        Assert.NotEmpty(keyFiles);
        foreach (var file in keyFiles)
        {
            var fileMode = File.GetUnixFileMode(file);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, fileMode);
        }
    }

    [Fact]
    public void DeploymentPathsRejectTraversalAndAllowAppScopedOverride()
    {
        var app = new WebApp
        {
            Id = Guid.NewGuid(),
            Name = "my-app",
            DeploymentMode = AppDeploymentMode.GitCompose,
            ComposeFilePath = "../../../etc/cron.d/evil"
        };

        Assert.Throws<InvalidDataException>(() => AppDeploymentPaths.ComposePath(app));
        Assert.Throws<InvalidDataException>(() => AppDeploymentPaths.WorkingDirectory(app));
        Assert.Throws<InvalidDataException>(() => AppDeploymentPaths.EnsurePathInsideApp(app, "/root/.ssh/authorized_keys"));
        Assert.Throws<InvalidDataException>(() => AppDeploymentPaths.EnsurePathInsideApp(app, "/opt/devopstools/apps/my-app/../../etc/passwd"));

        var valid = AppDeploymentPaths.EnsurePathInsideApp(app, "/opt/devopstools/apps/my-app/docker-compose.sindri.override.yml");
        Assert.Equal("/opt/devopstools/apps/my-app/docker-compose.sindri.override.yml", valid);
    }

    [Fact]
    public async Task BlueprintImportSkipsAppsWithTraversalPaths()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        var maliciousJson = """
            {
              "schemaVersion": 1,
              "exportedAt": "2026-01-01T00:00:00Z",
              "servers": [{
                "name": "Lab", "host": "192.0.2.10", "port": 22, "username": "root",
                "privateKey": "test-key", "dockerInstalled": true,
                "apps": [
                  {
                    "name": "evil-compose", "sourceType": "Git",
                    "dockerfilePath": "Dockerfile", "deploymentMode": "GitCompose",
                    "composeFilePath": "../../../etc/cron.d/evil",
                    "internalPort": 8080, "extraPorts": [], "images": [],
                    "repoUrl": "https://example.test/repo.git", "branch": "main"
                  },
                  {
                    "name": "evil-docker", "sourceType": "Git",
                    "dockerfilePath": "../../etc/passwd", "deploymentMode": "Dockerfile",
                    "internalPort": 8080, "extraPorts": [], "images": [],
                    "repoUrl": "https://example.test/repo.git", "branch": "main"
                  }
                ]
              }]
            }
            """;

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(maliciousJson, Encoding.UTF8, "application/json"), "file", "sindri-blueprint.json");
        form.Add(new StringContent("true"), "deploy");

        using var import = await client.PostAsync("/api/backups/blueprint/import", form);
        import.EnsureSuccessStatusCode();
        var result = (await import.Content.ReadFromJsonAsync<BlueprintImportResultDto>())!;

        Assert.Equal(0, result.CreatedApps);
        Assert.Equal(2, result.SkippedApps);
        Assert.Empty(panel.Ssh.Files);
    }

    [Fact]
    public async Task BlueprintAndFullBackupRequireStrongPassphraseAndStandaloneManifestOmitsEnv()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        using var emptyPass = await client.PostAsJsonAsync("/api/backups/blueprint/export", new { });
        Assert.Equal(HttpStatusCode.BadRequest, emptyPass.StatusCode);

        using var shortPass = await client.PostAsJsonAsync("/api/backups/blueprint/export", new { passphrase = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, shortPass.StatusCode);

        // Create a dummy destination to verify full backup rejects unencrypted / short passphrase
        using var destRes = await client.PostAsJsonAsync("/api/backups/destinations", new
        {
            name = "s3-backup",
            providerType = BackupProviderTypes.S3,
            basePath = "backups",
            bucket = "my-bucket",
            region = "us-east-1",
            accessKeyId = "AKIATEST",
            secretAccessKey = "secret-key-value"
        });
        destRes.EnsureSuccessStatusCode();
        var dest = (await destRes.Content.ReadFromJsonAsync<JsonElement>());
        var destId = dest.GetProperty("id").GetGuid();

        using var unencryptedFull = await client.PostAsJsonAsync("/api/backups/full/start", new
        {
            destinationId = destId,
            encryptBlueprint = false,
            passphrase = "valid-passphrase-123"
        });
        Assert.Equal(HttpStatusCode.BadRequest, unencryptedFull.StatusCode);

        using var shortFull = await client.PostAsJsonAsync("/api/backups/full/start", new
        {
            destinationId = destId,
            encryptBlueprint = true,
            passphrase = "too-short"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortFull.StatusCode);

        // Standalone manifest omits .env secrets; encrypted bundle includes them inside ciphertext
        var server = new Server { Id = Guid.NewGuid(), Name = "srv", Host = "192.0.2.10" };
        var app = new WebApp { Id = Guid.NewGuid(), Name = "app" };
        var inspection = new AppStackInspection(
            "/opt/devopstools/apps/app/docker-compose.yml",
            "/opt/devopstools/apps/app/.env",
            null,
            "services: {}",
            "DB_PASSWORD=supersecret",
            null,
            [],
            []);

        var standalone = AppBackupService.BuildManifest(server, app, "data.tar.zst", [], [], inspection, includeEnvContent: false);
        Assert.Null(standalone.EnvContent);

        var bundle = AppBackupService.BuildManifest(server, app, "data.tar.zst", [], [], inspection, includeEnvContent: true);
        Assert.Equal("DB_PASSWORD=supersecret", bundle.EnvContent);
        var encrypted = BlueprintCrypto.Encrypt(JsonSerializer.Serialize(bundle), "strong-passphrase-123");
        Assert.DoesNotContain("supersecret", encrypted);
        var decrypted = BlueprintCrypto.Decrypt(encrypted, "strong-passphrase-123");
        Assert.Contains("supersecret", decrypted);
    }

    [Fact]
    public async Task RegistrationDefaultsToDisabledAndRateLimitsAuthEndpoints()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["RateLimiting:AuthPermitLimit"] = "3"
        });

        await using (var scope = panel.Services.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<SystemSettingsService>();
            var emptySnapshot = new SystemSettingsSnapshot(false, null, null, false, false, false, false, null, null);
            Assert.Equal(RegistrationModes.Disabled, settings.GetRegistrationMode(emptySnapshot));
        }

        using var anon = panel.CreateClient();
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (var i = 0; i < 4; i++)
        {
            using var res = await anon.PostAsJsonAsync("/api/auth/login", new
            {
                email = "nobody@example.test",
                password = "wrong-password"
            });
            lastStatus = res.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests)
            {
                break;
            }
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Fact]
    public void DownloadScriptPreScansArchiveAndEnforcesSafeTarFlags()
    {
        var server = new Server { Username = "root", Host = "192.0.2.10" };
        var script = RemoteBackupScriptFactory.BuildDownloadCommand(
            server, "/opt/devopstools/.cfg", "sindri-rclone-1", "a/b/data.tar.zst", "/opt/devopstools/.ext");

        Assert.Contains("tar --zstd -tvf", script, StringComparison.Ordinal);
        Assert.Contains("--no-overwrite-dir", script, StringComparison.Ordinal);
        Assert.Contains("--no-same-owner", script, StringComparison.Ordinal);
        Assert.Contains("--no-same-permissions", script, StringComparison.Ordinal);
        Assert.Contains("--env-file", script, StringComparison.Ordinal);
        Assert.DoesNotContain("rclone.conf", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuthFallbackPolicyCsrfSignalROriginAntiEnumerationAndSecureCookiesHold()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["App:PublicBaseUrl"] = "https://panel.example.test"
        });

        using var rawAnon = panel.CreateRawClient();
        using var unauthServers = await rawAnon.GetAsync("/api/servers");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthServers.StatusCode);

        using var health = await rawAnon.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        // Setup behind an HTTPS reverse proxy sets Secure flag on cookie
        using var setupReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/setup")
        {
            Content = JsonContent.Create(TestPanel.Credentials())
        };
        setupReq.Headers.Add("X-Forwarded-Proto", "https");
        using var setupRes = await rawAnon.SendAsync(setupReq);
        setupRes.EnsureSuccessStatusCode();
        var setCookie = Assert.Single(setupRes.Headers.GetValues("Set-Cookie"));
        Assert.Contains("; secure", setCookie, StringComparison.OrdinalIgnoreCase);

        // Authenticated mutating request WITHOUT X-CSRF-TOKEN is rejected (400 CSRF_INVALID)
        using var noCsrfReq = new HttpRequestMessage(HttpMethod.Post, "/api/servers")
        {
            Content = JsonContent.Create(new { name = "x", host = "192.0.2.10", port = 22, username = "root", privateKey = "k" })
        };
        noCsrfReq.Headers.Add("X-Forwarded-Proto", "https");
        noCsrfReq.Headers.Add("Cookie", setCookie.Split(';', 2)[0]);
        using var noCsrfRes = await rawAnon.SendAsync(noCsrfReq);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrfRes.StatusCode);
        var csrfErr = await noCsrfRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CSRF_INVALID", csrfErr.GetProperty("code").GetString());

        // Cross-origin SignalR handshake is rejected with 403
        using var crossOriginHub = new HttpRequestMessage(HttpMethod.Post, "/hubs/terminal/negotiate?negotiateVersion=1");
        crossOriginHub.Headers.Add("X-Forwarded-Proto", "https");
        crossOriginHub.Headers.Add("Cookie", setCookie.Split(';', 2)[0]);
        crossOriginHub.Headers.Add("Origin", "https://evil.example.test");
        using var hubRes = await rawAnon.SendAsync(crossOriginHub);
        Assert.Equal(HttpStatusCode.Forbidden, hubRes.StatusCode);

        // Email enumeration check: registering existing vs new email returns 200 with identical message
        using var dupReg = await rawAnon.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.test",
            password = "test-password-123"
        });
        Assert.Equal(HttpStatusCode.OK, dupReg.StatusCode);
        using var newReg = await rawAnon.PostAsJsonAsync("/api/auth/register", new
        {
            email = "fresh@example.test",
            password = "test-password-123"
        });
        Assert.Equal(HttpStatusCode.OK, newReg.StatusCode);
        var dupMsg = (await dupReg.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        var newMsg = (await newReg.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString();
        Assert.Equal(newMsg, dupMsg);
    }

    [Fact]
    public void ShellQuoteAndCommandBuilderQuoteSafelyAndRejectNullBytes()
    {
        Assert.Equal("'alice'\\''s-app'", ShellQuote.Single("alice's-app"));
        Assert.Throws<ArgumentException>(() => ShellQuote.Single("bad\0arg"));

        var cmd = new ShellCommandBuilder()
            .Add("forgejo admin user create")
            .Flag("--username", "o'connor")
            .Flag("--email", "a@b.c")
            .Build();
        Assert.Equal("forgejo admin user create --username 'o'\\''connor' --email 'a@b.c'", cmd);
    }

    [Fact]
    public async Task SafeHttpHandlerBlocksLoopbackBeforeTcpConnect()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        var guard = panel.Services.GetRequiredService<HostGuardService>();

        using var baseClient = panel.CreateRawClient();
        using var safeHttp = new HttpClient(SafeHttpHandlerFactory.Create(guard))
        {
            BaseAddress = baseClient.BaseAddress
        };

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => safeHttp.GetAsync("/health"));
        Assert.IsType<HostGuardException>(ex.InnerException);
    }

    [Fact]
    public async Task BackupStorageEnforcesRuntimeSsrfAndKeepsTokensOutOfIni()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["GOOGLE_CLIENT_ID"] = "client-id-123",
            ["GOOGLE_CLIENT_SECRET"] = "super-secret-client-secret"
        });
        using var admin = panel.CreateClient();
        using var member = panel.CreateClient();
        await TestPanel.SetupAsync(admin);

        // Register a non-admin user
        var memberCreds = TestPanel.Credentials("member-backup@example.test");
        using (var reg = await member.PostAsJsonAsync("/api/auth/register", memberCreds))
            reg.EnsureSuccessStatusCode();
        using (var ver = await member.PostAsJsonAsync("/api/auth/verify-email", new { token = panel.Email.VerificationToken }))
            ver.EnsureSuccessStatusCode();
        using (var login = await member.PostAsJsonAsync("/api/auth/login", memberCreds))
            login.EnsureSuccessStatusCode();

        // Non-admin cannot save a destination pointing at cloud metadata
        using var ssrfDest = await member.PostAsJsonAsync("/api/backups/destinations", new
        {
            name = "meta-webdav",
            providerType = BackupProviderTypes.WebDav,
            basePath = "backups",
            url = "http://169.254.169.254/latest/meta-data",
            bearerToken = "tok-123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, ssrfDest.StatusCode);

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<BackupStorageService>();
        var memberUser = await db.Users.SingleAsync(u => u.Email == "member-backup@example.test");
        var adminUser = await db.Users.SingleAsync(u => u.Email == "admin@example.test");

        // Runtime SSRF enforcement inside BuildConfigAsync for a saved non-admin private destination
        var savedPrivate = new BackupDestination
        {
            Id = Guid.NewGuid(),
            OwnerUserId = memberUser.Id,
            Name = "lan-webdav",
            ProviderType = BackupProviderTypes.WebDav,
            BasePath = "backups",
            EncryptedCredentialsJson = storage.EncryptCredentials(new WebDavCredentials(
                Url: "http://192.168.1.50/webdav",
                BearerToken: "secret-bearer-token"))
        };
        await Assert.ThrowsAsync<HostGuardException>(() =>
            storage.BuildConfigAsync(savedPrivate, "/sindri-keys", CancellationToken.None));

        // Tokens/secrets stay out of IniContent and go only to single-line EnvFileContent
        var webdavPublic = new BackupDestination
        {
            Id = Guid.NewGuid(),
            OwnerUserId = adminUser.Id,
            Name = "public-webdav",
            ProviderType = BackupProviderTypes.WebDav,
            BasePath = "backups",
            EncryptedCredentialsJson = storage.EncryptCredentials(new WebDavCredentials(
                Url: "https://webdav.example.test/dav",
                BearerToken: "webdav-bearer-secret"))
        };
        var webdavCfg = await storage.BuildConfigAsync(webdavPublic, "/sindri-keys", CancellationToken.None);
        Assert.DoesNotContain("webdav-bearer-secret", webdavCfg.IniContent, StringComparison.Ordinal);
        Assert.Contains("RCLONE_CONFIG_SINDRI_BEARER_TOKEN=webdav-bearer-secret", webdavCfg.EnvFileContent, StringComparison.Ordinal);

        var gdrive = new BackupDestination
        {
            Id = Guid.NewGuid(),
            OwnerUserId = adminUser.Id,
            Name = "gdrive",
            ProviderType = BackupProviderTypes.GoogleDrive,
            BasePath = "backups",
            EncryptedCredentialsJson = storage.EncryptCredentials(new GoogleDriveCredentials(
                RefreshToken: "refresh-token-secret",
                AccessToken: "access-token-secret"))
        };
        var gdriveCfg = await storage.BuildConfigAsync(gdrive, "/sindri-keys", CancellationToken.None);
        Assert.DoesNotContain("super-secret-client-secret", gdriveCfg.IniContent, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh-token-secret", gdriveCfg.IniContent, StringComparison.Ordinal);
        Assert.Contains("RCLONE_CONFIG_SINDRI_CLIENT_SECRET=super-secret-client-secret", gdriveCfg.EnvFileContent, StringComparison.Ordinal);
        Assert.Contains("refresh-token-secret", gdriveCfg.EnvFileContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GoogleDriveOAuthRedactsErrorResponsesFromLogs()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["GOOGLE_CLIENT_ID"] = "client-id-123",
            ["GOOGLE_CLIENT_SECRET"] = "client-secret-123"
        });

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = "oauth@example.test",
            IsEmailConfirmed = true,
            Role = UserRoles.User
        };
        var dest = new BackupDestination
        {
            Id = Guid.NewGuid(),
            OwnerUserId = user.Id,
            Name = "gdrive",
            ProviderType = BackupProviderTypes.GoogleDrive,
            BasePath = "backups",
            EncryptedCredentialsJson = "placeholder"
        };
        db.Users.Add(user);
        db.BackupDestinations.Add(dest);
        await db.SaveChangesAsync();

        var logger = new CapturingLogger<GoogleDriveOAuthService>();
        var fakeHttp = new FakeHttpClientFactory(new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":"invalid_grant","access_token":"LEAKED_SECRET_TOKEN_XYZ"}""", Encoding.UTF8, "application/json")
        });

        var oauth = new GoogleDriveOAuthService(
            db,
            scope.ServiceProvider.GetRequiredService<SecretProtector>(),
            scope.ServiceProvider.GetRequiredService<SystemSettingsService>(),
            fakeHttp,
            scope.ServiceProvider.GetRequiredService<IMemoryCache>(),
            scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(),
            logger);

        var auth = await oauth.BuildAuthUrlAsync(dest.Id, user.Id, "https://panel.example.test", CancellationToken.None);
        var state = Uri.UnescapeDataString(auth.AuthUrl.Split("state=", 2)[1].Split('&', 2)[0]);

        var result = await oauth.HandleCallbackAsync(state, "bad-code", null, user.Id, "https://panel.example.test", CancellationToken.None);
        Assert.False(result.Success);
        Assert.NotEmpty(logger.Messages);
        Assert.All(logger.Messages, msg => Assert.DoesNotContain("LEAKED_SECRET_TOKEN_XYZ", msg, StringComparison.Ordinal));
        Assert.Contains(logger.Messages, msg => msg.Contains("invalid_grant", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CsrfValidAndInvalidTokensAndSameOriginSignalRNegotiate()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        // Valid CSRF token via TestPanel.CreateClient() succeeds
        using var okRes = await client.PostAsJsonAsync("/api/servers", new
        {
            name = "valid-node",
            host = "192.0.2.10",
            port = 22,
            username = "root",
            privateKey = "test-key"
        });
        Assert.Equal(HttpStatusCode.Created, okRes.StatusCode);

        // Bogus CSRF token is rejected with 400 CSRF_INVALID
        using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/servers")
        {
            Content = JsonContent.Create(new { name = "x", host = "192.0.2.11", port = 22, username = "root", privateKey = "k" })
        };
        badReq.Headers.Add("X-CSRF-TOKEN", "bogus-token");
        using var badRes = await client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);
        var badJson = await badRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("CSRF_INVALID", badJson.GetProperty("code").GetString());

        // Same-origin SignalR negotiate passes SignalROriginMiddleware
        var baseOrigin = client.BaseAddress!.GetLeftPart(UriPartial.Authority);
        using var sameOriginHub = new HttpRequestMessage(HttpMethod.Post, "/hubs/terminal/negotiate?negotiateVersion=1");
        sameOriginHub.Headers.Add("Origin", baseOrigin);
        using var sameHubRes = await client.SendAsync(sameOriginHub);
        Assert.Equal(HttpStatusCode.OK, sameHubRes.StatusCode);
    }

    [Fact]
    public async Task CsrfEndpointWorksWithoutForwardedHttpsAndSetsSecureWhenForwardedHttps()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["App:PublicBaseUrl"] = "https://panel.example.test"
        });
        using var httpRaw = panel.CreateRawClient();
        using var httpCsrf = await httpRaw.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, httpCsrf.StatusCode);

        using var httpsRaw = panel.CreateRawClient();
        using var httpsReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        httpsReq.Headers.Add("X-Forwarded-Proto", "https");
        using var httpsCsrf = await httpsRaw.SendAsync(httpsReq);
        Assert.Equal(HttpStatusCode.OK, httpsCsrf.StatusCode);
        var csrfCookie = Assert.Single(httpsCsrf.Headers.GetValues("Set-Cookie"));
        Assert.Contains("; secure", csrfCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResourceAuthorizationServiceEnforcesOwnershipAndHostGuard()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var authz = scope.ServiceProvider.GetRequiredService<ResourceAuthorizationService>();

        var ownerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var server = new Server
        {
            Id = Guid.NewGuid(),
            OwnerUserId = ownerId,
            Name = "private-node",
            Host = "10.0.0.5",
            Port = 22,
            Username = "root",
            EncryptedPrivateKey = "k"
        };
        db.Servers.Add(server);
        await db.SaveChangesAsync();

        var ownerActor = new ActorContext(ownerId, "u@example.test", UserRoles.User, null);
        var adminActor = new ActorContext(adminId, "admin@example.test", UserRoles.Admin, null);

        var owned = await authz.RequireOwnedServerAsync(ownerActor, server.Id, checkHost: false);
        Assert.Equal(server.Id, owned.Id);

        // Even an Admin does not implicitly own another user's server
        await Assert.ThrowsAsync<NotFoundException>(() =>
            authz.RequireOwnedServerAsync(adminActor, server.Id, checkHost: false));

        // Non-admin owner is still subject to HostGuard when checkHost=true
        await Assert.ThrowsAsync<HostGuardException>(() =>
            authz.RequireOwnedServerAsync(ownerActor, server.Id, checkHost: true));
    }

    private sealed class FakeHttpClientFactory(HttpResponseMessage response) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler(response));

        private sealed class StubHandler(HttpResponseMessage response) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(response);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
