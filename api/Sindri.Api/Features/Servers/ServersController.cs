using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevOpsTools.Api.Features.Alerts;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers")]
public partial class ServersController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    HostGuardService hostGuard,
    SshKeyBootstrapService bootstrap,
    ServerSyncService syncService,
    ServerSetupService setup,
    MonitoringControlService monitoringControl,
    IOptions<SmtpOptions> smtpOptions,
    IMemoryCache cache,
    IAuditService audit,
    ServerRegistrationLock registrationLock,
    CheckServerIdentityHandler serverIdentity) : ControllerBase
{
    private Task<Server?> FindOwnedServerAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return db.Servers.FirstOrDefaultAsync(s => s.Id == id && s.OwnerUserId == userId, ct);
    }

    [HttpGet]
    public async Task<ActionResult<List<ServerDto>>> GetAll(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var servers = await db.Servers
            .Where(s => s.OwnerUserId == userId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        return servers.Select(ServerDto.FromEntity).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ServerDto>> GetById(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        return ServerDto.FromEntity(server);
    }

    [HttpPost]
    public async Task<ActionResult<ServerDto>> Create([FromBody] CreateServerRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var isAdmin = User.IsAdmin();
        var host = ServerIdentity.NormalizeHost(request.Host);
        var port = ServerIdentity.NormalizePort(request.Port);
        using var registration = await registrationLock.AcquireAsync(userId, ct);
        var duplicate = await serverIdentity.CheckAddressAsync(userId, null, host, port, ct);
        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        try
        {
            await hostGuard.EnsureAllowedHostAsync(host, isAdmin, ct);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (HostResolutionException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        var maxSortOrder = await db.Servers
            .Where(s => s.OwnerUserId == userId)
            .MaxAsync(s => (int?)s.SortOrder, ct);
        var nextSortOrder = (maxSortOrder ?? -1) + 1;

        var server = new Server
        {
            Id = Guid.NewGuid(),
            OwnerUserId = userId,
            Name = request.Name.Trim(),
            Host = host,
            Port = port,
            Username = request.Username.Trim(),
            EncryptedPrivateKey = secretProtector.Protect(request.PrivateKey.Trim()),
            EncryptedPassphrase = secretProtector.ProtectOptional(request.Passphrase),
            DockerInstalled = false,
            IsMonitoringEnabled = request.IsMonitoringEnabled,
            SortOrder = nextSortOrder,
            CreatedAt = DateTime.UtcNow
        };

        try
        {
            duplicate = await serverIdentity.ProbeAsync(server, isAdmin, allowUnreachable: true, ct);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }

        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        db.Servers.Add(server);
        await db.SaveChangesAsync(ct);
        registration.Dispose();
        OverviewController.InvalidateCache(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.ServerCreate,
            AuditTargetTypes.Server,
            server.Id.ToString(),
            server.Name,
            $"{server.Username}@{server.Host}:{server.Port}"));

        if (server.IsMonitoringEnabled)
        {
            monitoringControl.WakeUp();
        }

        var dto = ServerDto.FromEntity(server);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    [HttpPost("{id:guid}/dns/verify")]
    public async Task<ActionResult<DnsVerificationResult>> VerifyDns(
        Guid id,
        [FromBody] VerifyDnsRequest request,
        [FromServices] DnsVerificationService dns,
        CancellationToken ct)
    {
        var domain = DnsVerificationService.NormalizeDomain(request.Domain);
        if (domain is null)
        {
            return BadRequest(new { error = "Enter a valid domain (e.g. app.example.com)." });
        }

        var userId = User.GetRequiredUserId();
        var host = await db.Servers
            .Where(server => server.Id == id && server.OwnerUserId == userId)
            .Select(server => server.Host)
            .SingleOrDefaultAsync(ct);
        if (host is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        return await dns.VerifyAsync(domain, host, ct);
    }

    [HttpPut("reorder")]
    public async Task<IActionResult> Reorder([FromBody] ReorderServersRequest request, CancellationToken ct)
    {
        if (request.OrderedIds is null || request.OrderedIds.Count == 0)
        {
            return BadRequest(new { error = "orderedIds must not be empty." });
        }

        if (request.OrderedIds.Distinct().Count() != request.OrderedIds.Count)
        {
            return BadRequest(new { error = "orderedIds must not contain duplicate server IDs." });
        }

        var userId = User.GetRequiredUserId();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var serversById = await db.Servers
            .Where(s => s.OwnerUserId == userId && request.OrderedIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);

        for (var i = 0; i < request.OrderedIds.Count; i++)
        {
            if (serversById.TryGetValue(request.OrderedIds[i], out var server))
            {
                server.SortOrder = i;
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        OverviewController.InvalidateCache(cache, userId);

        return Ok(new { success = true });
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ServerDto>> Update(Guid id, [FromBody] UpdateServerRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        using var registration = await registrationLock.AcquireAsync(userId, ct);
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var isAdmin = User.IsAdmin();
        var nextHost = ServerIdentity.NormalizeHost(request.Host);
        var nextPort = ServerIdentity.NormalizePort(request.Port);
        var hostOrPortChanged = !ServerIdentity.MatchesAddress(server, nextHost, nextPort);
        var duplicate = await serverIdentity.CheckAddressAsync(userId, id, nextHost, nextPort, ct);
        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        if (!isAdmin)
        {
            try
            {
                await hostGuard.EnsureAllowedHostAsync(nextHost, isAdmin, ct);
            }
            catch (HostGuardException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
            }
            catch (HostResolutionException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        var previousName = server.Name;
        var previousHost = server.Host;
        var previousPort = server.Port;
        var previousUsername = server.Username;
        var previousMonitoring = server.IsMonitoringEnabled;

        if (hostOrPortChanged)
        {
            server.Architecture = null;
            server.MachineId = null;
        }

        server.Name = request.Name.Trim();
        server.Host = nextHost;
        server.Port = nextPort;
        server.Username = request.Username.Trim();

        if (!string.IsNullOrWhiteSpace(request.PrivateKey))
        {
            server.EncryptedPrivateKey = secretProtector.Protect(request.PrivateKey.Trim());
        }

        if (request.ClearPassphrase)
        {
            server.EncryptedPassphrase = null;
        }
        else if (!string.IsNullOrEmpty(request.Passphrase))
        {
            server.EncryptedPassphrase = secretProtector.Protect(request.Passphrase);
        }

        if (server.MachineId is null || hostOrPortChanged
            || !string.Equals(previousUsername, server.Username, StringComparison.Ordinal)
            || !string.IsNullOrWhiteSpace(request.PrivateKey)
            || request.ClearPassphrase || !string.IsNullOrEmpty(request.Passphrase))
        {
            try
            {
                duplicate = await serverIdentity.ProbeAsync(server, isAdmin, allowUnreachable: true, ct);
            }
            catch (HostGuardException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
            }
        }
        else
        {
            duplicate = await serverIdentity.CheckMachineAsync(userId, id, server.MachineId, ct);
        }

        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        var wakeMonitoring = false;
        if (request.IsMonitoringEnabled.HasValue && server.IsMonitoringEnabled != request.IsMonitoringEnabled.Value)
        {
            wakeMonitoring = await ApplyServerMonitoringStateAsync(server, request.IsMonitoringEnabled.Value, ct);
        }

        await db.SaveChangesAsync(ct);
        registration.Dispose();
        OverviewController.InvalidateCache(cache, server.OwnerUserId);

        if (wakeMonitoring)
        {
            monitoringControl.WakeUp();
        }

        var changes = new List<string>();
        if (!string.Equals(previousName, server.Name, StringComparison.Ordinal)) changes.Add("name");
        if (!string.Equals(previousHost, server.Host, StringComparison.OrdinalIgnoreCase)) changes.Add("host");
        if (previousPort != server.Port) changes.Add("port");
        if (!string.Equals(previousUsername, server.Username, StringComparison.Ordinal)) changes.Add("username");
        if (!string.IsNullOrWhiteSpace(request.PrivateKey)) changes.Add("private key");
        if (request.ClearPassphrase) changes.Add("passphrase cleared");
        else if (!string.IsNullOrEmpty(request.Passphrase)) changes.Add("passphrase");
        if (request.IsMonitoringEnabled.HasValue && previousMonitoring != server.IsMonitoringEnabled) changes.Add("monitoring");

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.ServerUpdate,
            AuditTargetTypes.Server,
            server.Id.ToString(),
            server.Name,
            changes.Count == 0 ? null : $"Changed: {string.Join(", ", changes)}"));

        return ServerDto.FromEntity(server);
    }

    [HttpPatch("{id:guid}/monitoring")]
    public async Task<ActionResult<ServerDto>> ToggleMonitoring(
        Guid id,
        [FromBody] ToggleServerMonitoringRequest? request,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var targetEnabled = request?.IsMonitoringEnabled ?? !server.IsMonitoringEnabled;
        var wakeMonitoring = await ApplyServerMonitoringStateAsync(server, targetEnabled, ct);
        await db.SaveChangesAsync(ct);

        if (wakeMonitoring)
        {
            monitoringControl.WakeUp();
        }

        return Ok(ServerDto.FromEntity(server));
    }

    private async Task<bool> ApplyServerMonitoringStateAsync(Server server, bool enabled, CancellationToken ct)
    {
        server.IsMonitoringEnabled = enabled;
        monitoringControl.ClearServerState(server.Id);

        if (!enabled)
        {
            var openIncidents = await db.ActiveIncidents
                .Where(i => i.ServerId == server.Id && i.ResolvedAtUtc == null)
                .ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var incident in openIncidents)
            {
                incident.ResolvedAtUtc = now;
            }
            return false;
        }

        return true;
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var server = await db.Servers.FirstOrDefaultAsync(s => s.Id == id && s.OwnerUserId == userId, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (await db.DeploymentRecords.AnyAsync(d => d.ServerId == id && d.WebAppId != null
            && d.FinishedAt == null && (d.Status == "Queued" || d.Status == "InProgress"), ct))
        {
            return Conflict(new { error = "Wait for the active application deployments to finish before removing this server." });
        }

        var deletedName = server.Name;
        var deletedHost = $"{server.Username}@{server.Host}:{server.Port}";

        db.Servers.Remove(server);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        monitoringControl.ClearServerState(id);
        OverviewController.InvalidateCache(cache, userId);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Server,
            AuditActions.ServerDelete,
            AuditTargetTypes.Server,
            id.ToString(),
            deletedName,
            deletedHost));

        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    public async Task<ActionResult<TestConnectionResponse>> TestConnection(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        using var registration = await registrationLock.AcquireAsync(userId, ct);
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var duplicate = await serverIdentity.CheckAddressAsync(
            userId, id, ServerIdentity.NormalizeHost(server.Host), server.Port, ct);
        if (duplicate is not null)
        {
            return Conflict(duplicate);
        }

        var isAdmin = User.IsAdmin();

        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            duplicate = await serverIdentity.ProbeAsync(server, isAdmin, allowUnreachable: false, ct);
            if (duplicate is not null)
            {
                return Conflict(duplicate);
            }

            // Save the identity even if a subsequent OS or Docker check fails.
            await db.SaveChangesAsync(ct);

            var os = await ServerOs.DetectAsync(ssh, server, ct);

            var architecture = await ServerArchitecture.DetectAsync(ssh, server, ct);

            var dockerCheckCmd = server.Username == "root"
                ? "docker --version"
                : "docker --version || sudo -n docker --version";
            var dockerResult = await ssh.RunCommandAsync(server, dockerCheckCmd, ct);
            var dockerInstalled = dockerResult.ExitCode == 0;

            var caddyEnabled = false;
            if (dockerInstalled)
            {
                var prefix = DockerCommandService.DockerPrefix(server);
                var caddyCheck = await ssh.RunCommandAsync(
                    server,
                    $"{prefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName} 2>/dev/null || echo false",
                    ct);
                caddyEnabled = string.Equals(caddyCheck.StdOut.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }

            server.Architecture = architecture;
            server.OsInfo = os.Name;
            server.OsCompatibility = os.Compatibility.ToString();
            server.DockerInstalled = dockerInstalled;
            server.CaddyEnabled = caddyEnabled;
            await db.SaveChangesAsync(ct);
            registration.Dispose();

            var syncResult = new ServerSyncResult(0, 0);
            try
            {
                syncResult = await syncService.SyncServerResourcesAsync(id, ct);
            }
            catch
            {
                // Sync failure should not fail the connection test itself
            }

            var msg = dockerInstalled
                ? $"Connected successfully. {dockerResult.StdOut.Trim()}"
                : "Connected successfully. Docker is not installed yet.";

            return Ok(new TestConnectionResponse(
                true,
                msg,
                server.OsInfo,
                server.DockerInstalled,
                server.CaddyEnabled,
                syncResult.ImportedServicesCount,
                syncResult.ImportedAppsCount,
                server.Architecture,
                server.OsCompatibility));
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Ok(new TestConnectionResponse(false, ex.Message, server.OsInfo, server.DockerInstalled, server.CaddyEnabled, Architecture: server.Architecture, OsCompatibility: server.OsCompatibility));
        }
    }

    [HttpPost("{id:guid}/sync")]
    public async Task<ActionResult<ServerSyncResult>> SyncResources(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var isAdmin = User.IsAdmin();

        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);

            server.Architecture = await ServerArchitecture.DetectAsync(ssh, server, ct);
            await db.SaveChangesAsync(ct);
            var result = await syncService.SyncServerResourcesAsync(id, ct);
            return Ok(result);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/caddy/enable")]
    public async Task<ActionResult<ServerDto>> EnableCaddy(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker must be installed before enabling Caddy Auto-HTTPS." });
        }

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            await setup.EnableCaddyAsync(server, ct);
            return Ok(ServerDto.FromEntity(server));
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpGet("{id:guid}/metrics")]
    public async Task<ActionResult<ServerMetricsResponse>> GetMetrics(Guid id, [FromQuery] bool force = false, CancellationToken ct = default)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!force && !server.AutoMetricsEnabled)
        {
            ServerMetricsDto? cached = null;
            if (!string.IsNullOrEmpty(server.MetricsSnapshotJson))
            {
                try
                {
                    cached = System.Text.Json.JsonSerializer.Deserialize<ServerMetricsDto>(server.MetricsSnapshotJson);
                }
                catch (System.Text.Json.JsonException)
                {
                    // Corrupt snapshot: treat as not measured yet.
                }
            }

            return Ok(new ServerMetricsResponse(cached, false, server.MetricsUpdatedAt));
        }

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            var collected = await ServerMetricsCollector.CollectAsync(ssh, server, ct);
            server.MetricsSnapshotJson = System.Text.Json.JsonSerializer.Serialize(collected.Metrics);
            server.MetricsUpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Ok(new ServerMetricsResponse(collected.Metrics, server.AutoMetricsEnabled, server.MetricsUpdatedAt));
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPatch("{id:guid}/metrics-settings")]
    public async Task<ActionResult<ServerDto>> UpdateMetricsSettings(Guid id, [FromBody] UpdateMetricsSettingsRequest request, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        server.AutoMetricsEnabled = request.AutoMetricsEnabled;
        await db.SaveChangesAsync(ct);
        return Ok(ServerDto.FromEntity(server));
    }

    [HttpPost("{id:guid}/docker/prune")]
    public async Task<ActionResult<DockerPruneResultDto>> PruneDocker(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        const string pruneScript = """
            export LC_ALL=C
            if docker ps -q >/dev/null 2>&1; then
              DOCKER="docker"
            elif sudo -n docker ps -q >/dev/null 2>&1; then
              DOCKER="sudo -n docker"
            else
              echo "Docker is not available or permission denied (tried 'docker' and 'sudo -n docker')." >&2
              exit 1
            fi

            FREE_BEFORE=$(df -P -B1 / | tail -1 | awk '{print $(NF-2)}')
            echo "===FREE_BEFORE==="
            echo "$FREE_BEFORE"

            echo "===DETAILS_START==="
            echo "$ $DOCKER image prune -f"
            $DOCKER image prune -f 2>&1
            IMG_EXIT=$?
            if [ "$IMG_EXIT" -ne 0 ]; then
              exit "$IMG_EXIT"
            fi

            echo ""
            echo "$ $DOCKER builder prune -f"
            $DOCKER builder prune -f 2>&1
            BLD_EXIT=$?
            if [ "$BLD_EXIT" -ne 0 ]; then
              exit "$BLD_EXIT"
            fi
            echo "===DETAILS_END==="

            FREE_AFTER=$(df -P -B1 / | tail -1 | awk '{print $(NF-2)}')
            echo "===FREE_AFTER==="
            echo "$FREE_AFTER"
            """;

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
            var result = await ssh.RunCommandAsync(server, pruneScript, ct);
            if (result.ExitCode != 0)
            {
                var err = !string.IsNullOrWhiteSpace(result.StdErr)
                    ? result.StdErr.Trim()
                    : !string.IsNullOrWhiteSpace(result.StdOut)
                        ? ExtractSection(result.StdOut, "===DETAILS_START===", "===DETAILS_END===") ?? result.StdOut.Trim()
                        : $"Docker prune failed (exit {result.ExitCode}).";
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var freeBefore = ParseMarkerLong(result.StdOut, "===FREE_BEFORE===");
            var freeAfter = ParseMarkerLong(result.StdOut, "===FREE_AFTER===");
            var reclaimedBytes = Math.Max(0, freeAfter - freeBefore);
            var details = ExtractSection(result.StdOut, "===DETAILS_START===", "===DETAILS_END===") ?? string.Empty;

            return Ok(new DockerPruneResultDto(reclaimedBytes, details));
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/self-host")]
    public async Task<ActionResult<SelfHostPanelResponse>> SelfHostPanel(
        Guid id,
        [FromBody] SelfHostPanelRequest request,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var isAdmin = User.IsAdmin();
        try
        {
            await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
        }
        catch (HostGuardException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
        }
        catch (HostResolutionException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker must be installed before deploying SindriLab." });
        }

        var rawDomain = (request.Domain ?? string.Empty).Trim();
        if (rawDomain.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            rawDomain = rawDomain["https://".Length..];
        }
        else if (rawDomain.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            rawDomain = rawDomain["http://".Length..];
        }
        var domain = rawDomain.TrimEnd('/').ToLowerInvariant();

        if (!ValidDomainRegex().IsMatch(domain))
        {
            return BadRequest(new { error = "Please enter a valid domain name (e.g. panel.sindrilab.com)." });
        }

        var repoUrl = (request.GitRepoUrl ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(repoUrl)
            || (!repoUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !repoUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !repoUrl.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
            || !ValidGitUrlRegex().IsMatch(repoUrl))
        {
            return BadRequest(new { error = "Please enter a valid Git repository URL (https://, http://, or git@)." });
        }

        var branch = string.IsNullOrWhiteSpace(request.Branch) ? "main" : request.Branch.Trim();
        if (branch.StartsWith('-') || branch.Contains("..", StringComparison.Ordinal) || !ValidBranchRegex().IsMatch(branch))
        {
            return BadRequest(new { error = "Invalid Git branch name." });
        }

        var startedAt = DateTime.UtcNow;
        var logs = new StringBuilder();
        var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
        var sudo = isRoot ? string.Empty : "sudo -n ";
        var dockerPrefix = DockerCommandService.DockerPrefix(server);
        var safeUser = EscapeSingleQuotes(server.Username);
        var safeDomain = EscapeSingleQuotes(domain);
        var safeRepoUrl = EscapeSingleQuotes(repoUrl);
        var safeBranch = EscapeSingleQuotes(branch);
        var publicUrl = $"https://{domain}";
        var safePublicUrl = EscapeSingleQuotes(publicUrl);
        const string productionComposePath = "/opt/sindrilab/docker-compose.production.yml";

        var action = "deployed";
        string? commitHash = null;

        try
        {
            // Step 1: Ensure git, /opt/sindrilab, /opt/sindrilab/data, and clone or pull repo
            logs.AppendLine($"==> [1/5] Preparing /opt/sindrilab and syncing '{branch}' from {repoUrl}...");

            var extraSshPortRule = server.Port != 22
                ? $"{sudo}ufw allow from 172.16.0.0/12 to any port {server.Port} comment 'SindriLab Docker SSH' >/dev/null 2>&1 || true"
                : string.Empty;

            var syncRepoScript = $$"""
                set -e
                export LC_ALL=C

                if ! command -v git >/dev/null 2>&1; then
                  echo "Installing git..."
                  {{sudo}}DEBIAN_FRONTEND=noninteractive apt-get update -qq
                  {{sudo}}DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git
                fi

                {{sudo}}mkdir -p /opt/sindrilab
                {{(isRoot ? "" : $"{sudo}chown -R '{safeUser}':'{safeUser}' /opt/sindrilab")}}

                if [ -d /opt/sindrilab/.git ]; then
                  echo "===SINDRI_ACTION===updated"
                  git -C /opt/sindrilab remote set-url origin '{{safeRepoUrl}}'
                  git -C /opt/sindrilab fetch origin '{{safeBranch}}'
                  git -C /opt/sindrilab checkout '{{safeBranch}}' 2>/dev/null || git -C /opt/sindrilab checkout -B '{{safeBranch}}' "origin/{{safeBranch}}"
                  git -C /opt/sindrilab pull origin '{{safeBranch}}'
                else
                  echo "===SINDRI_ACTION===deployed"
                  if [ -z "$(ls -A /opt/sindrilab 2>/dev/null)" ]; then
                    git clone -b '{{safeBranch}}' '{{safeRepoUrl}}' /opt/sindrilab
                  else
                    git init /opt/sindrilab
                    git -C /opt/sindrilab remote add origin '{{safeRepoUrl}}'
                    git -C /opt/sindrilab fetch origin '{{safeBranch}}'
                    git -C /opt/sindrilab checkout -B '{{safeBranch}}' "origin/{{safeBranch}}"
                  fi
                fi

                mkdir -p /opt/sindrilab/data
                COMMIT_HASH=$(git -C /opt/sindrilab rev-parse --short HEAD 2>/dev/null || true)
                echo "===SINDRI_COMMIT===${COMMIT_HASH}"
                if [ -f {{productionComposePath}} ]; then
                  echo "===SINDRI_PRODUCTION_COMPOSE===true"
                fi
                """;

            var syncRepoResult = await ssh.RunCommandAsync(server, syncRepoScript, ct);
            AppendCommandOutput(logs, syncRepoResult);

            var parsedAction = ExtractPrefixedValue(syncRepoResult.StdOut, "===SINDRI_ACTION===");
            if (!string.IsNullOrWhiteSpace(parsedAction))
            {
                action = parsedAction;
            }

            var parsedCommit = ExtractPrefixedValue(syncRepoResult.StdOut, "===SINDRI_COMMIT===");
            if (!string.IsNullOrWhiteSpace(parsedCommit))
            {
                commitHash = parsedCommit;
            }

            if (syncRepoResult.ExitCode != 0)
            {
                var err = !string.IsNullOrWhiteSpace(syncRepoResult.StdErr)
                    ? syncRepoResult.StdErr.Trim()
                    : $"Failed to sync repository (exit {syncRepoResult.ExitCode}).";

                await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
            }

            var composeFiles = "-f /opt/sindrilab/docker-compose.yml";
            if (ExtractPrefixedValue(syncRepoResult.StdOut, "===SINDRI_PRODUCTION_COMPOSE===") == "true")
            {
                composeFiles += $" -f {productionComposePath}";
            }

            // Write /opt/sindrilab/.env securely via SFTP (preserving existing entries and syncing local SMTP settings if configured)
            var existingEnvResult = await ssh.RunCommandAsync(
                server,
                "if [ -f /opt/sindrilab/.env ]; then cat /opt/sindrilab/.env; fi",
                ct);
            var envLines = BuildSelfHostEnvContent(
                existingEnvResult.ExitCode == 0 ? existingEnvResult.StdOut : string.Empty,
                domain,
                publicUrl,
                smtpOptions.Value,
                out var syncedSmtp);

            await ssh.WriteFileAsync(server, "/opt/sindrilab/.env", envLines, ct);
            await ssh.RunCommandAsync(server, "chmod 600 /opt/sindrilab/.env", ct);
            if (syncedSmtp)
            {
                logs.AppendLine("Synced local SMTP configuration into /opt/sindrilab/.env (mode 600).");
            }

            var panelInspectCheck = await ssh.RunCommandAsync(
                server,
                $"{dockerPrefix}docker inspect -f '{{{{.State.Running}}}}|{{{{.Id}}}}' sindrilab-panel 2>/dev/null || echo 'false|'",
                ct);
            var inspectParts = panelInspectCheck.StdOut.Trim().Split('|', 2);
            var panelAlreadyRunning = inspectParts.Length > 0 &&
                string.Equals(inspectParts[0].Trim(), "true", StringComparison.OrdinalIgnoreCase);
            var remotePanelContainerId = inspectParts.Length > 1 ? inspectParts[1].Trim() : string.Empty;
            var localContainerId = Environment.MachineName.Trim();
            var isSameContainer = System.IO.File.Exists("/.dockerenv")
                && !string.IsNullOrWhiteSpace(localContainerId)
                && !string.IsNullOrWhiteSpace(remotePanelContainerId)
                && remotePanelContainerId.StartsWith(localContainerId, StringComparison.OrdinalIgnoreCase);
            var isSelfUpdate = panelAlreadyRunning &&
                (isSameContainer || string.Equals(Request.Host.Host, domain, StringComparison.OrdinalIgnoreCase));

            var buildScript = $$"""
                set -e
                export LC_ALL=C

                echo "==> [2/5] Checking UFW firewall rules for Docker bridge SSH..."
                if command -v ufw >/dev/null 2>&1 && {{sudo}}ufw status 2>/dev/null | grep -qi "Status: active"; then
                  {{sudo}}ufw allow from 172.16.0.0/12 to any port 22 comment 'SindriLab Docker SSH'
                  {{extraSshPortRule}}
                else
                  echo "UFW is not active; skipping firewall rule."
                fi

                echo "==> [3/5] Ensuring Docker reverse-proxy network ({{AppComposeGenerator.SharedNetworkName}})..."
                {{AppComposeGenerator.BuildEnsureNetworkCommand(dockerPrefix)}}

                echo "==> [4/5] Building sindrilab-panel Docker image..."
                {{dockerPrefix}}docker compose --progress plain {{composeFiles}} build
                """;

            var buildResult = await ssh.RunCommandAsync(server, buildScript, ct);
            AppendCommandOutput(logs, buildResult);

            if (buildResult.ExitCode != 0)
            {
                var err = !string.IsNullOrWhiteSpace(buildResult.StdErr)
                    ? buildResult.StdErr.Trim()
                    : $"Self-host image build failed (exit {buildResult.ExitCode}).";

                await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
            }

            if (!isSelfUpdate)
            {
                logs.AppendLine("==> Starting sindrilab-panel container...");
                var upScript =
                    $"trap '' HUP\n{dockerPrefix}docker compose --progress plain {composeFiles} up -d --no-build";
                var upResult = await ssh.RunCommandAsync(server, upScript, ct);
                AppendCommandOutput(logs, upResult);

                if (upResult.ExitCode != 0)
                {
                    var err = !string.IsNullOrWhiteSpace(upResult.StdErr)
                        ? upResult.StdErr.Trim()
                        : $"Self-host container startup failed (exit {upResult.ExitCode}).";

                    await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                }
            }

            // Step 5: Configure Caddy reverse proxy & reload cleanly
            logs.AppendLine($"==> [5/5] Configuring Caddy Auto-HTTPS for {publicUrl} -> sindrilab-panel:8080...");

            var caddyCheck = await ssh.RunCommandAsync(
                server,
                $"{dockerPrefix}docker inspect -f '{{{{.State.Running}}}}' {AppComposeGenerator.CaddyContainerName} 2>/dev/null || echo false",
                ct);
            var hasManagedCaddy = string.Equals(caddyCheck.StdOut.Trim(), "true", StringComparison.OrdinalIgnoreCase);

            if (hasManagedCaddy)
            {
                await ssh.RunCommandAsync(
                    server,
                    $"{dockerPrefix}docker network connect {AppComposeGenerator.SharedNetworkName} {AppComposeGenerator.CaddyContainerName} 2>/dev/null || true",
                    ct);
                logs.AppendLine($"Managed Caddy proxy ({AppComposeGenerator.CaddyContainerName}) is active; container labels route {publicUrl} -> sindrilab-panel:8080 with flush_interval -1 (WebSocket/SSE enabled).");
                server.CaddyEnabled = true;
            }
            else
            {
                var standaloneCaddyCheck = await ssh.RunCommandAsync(
                    server,
                    $"{dockerPrefix}docker ps --filter status=running --format '{{{{.Names}}}}|{{{{.Image}}}}' | grep -i 'caddy' | head -n 1 || true",
                    ct);

                var standaloneLine = standaloneCaddyCheck.StdOut.Trim();
                if (!string.IsNullOrWhiteSpace(standaloneLine))
                {
                    var parts = standaloneLine.Split('|', 2);
                    var caddyContainer = parts[0].Trim();
                    var caddyImage = parts.Length > 1 ? parts[1].Trim() : string.Empty;

                    if (!ContainerIdValidator.IsValid(caddyContainer))
                    {
                        var err = $"Detected Caddy container name '{caddyContainer}' is invalid.";
                        await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                    }

                    await ssh.RunCommandAsync(
                        server,
                        $"{dockerPrefix}docker network connect {AppComposeGenerator.SharedNetworkName} {caddyContainer} 2>/dev/null || true",
                        ct);

                    if (caddyImage.Contains("caddy-docker-proxy", StringComparison.OrdinalIgnoreCase))
                    {
                        logs.AppendLine($"Detected caddy-docker-proxy container '{caddyContainer}'; connected to {AppComposeGenerator.SharedNetworkName} for automatic label discovery.");
                    }
                    else
                    {
                        var caddyBlock = $$"""

                            {{domain}} {
                                reverse_proxy sindrilab-panel:8080 {
                                    flush_interval -1
                                    header_up Host {host}
                                    header_up X-Real-IP {remote_host}
                                    header_up X-Forwarded-For {remote_host}
                                    header_up X-Forwarded-Proto {scheme}
                                }
                            }
                            """;
                        var caddyBlockB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(caddyBlock + "\n"));

                        var updateCaddyCmd = $$$"""
                            set -e
                            CADDYFILE_SRC=$({{{dockerPrefix}}}docker inspect -f '{{range .Mounts}}{{if eq .Destination "/etc/caddy/Caddyfile"}}{{.Source}}{{end}}{{end}}' {{{caddyContainer}}} 2>/dev/null || true)
                            if [ -n "$CADDYFILE_SRC" ] && [ -f "$CADDYFILE_SRC" ]; then
                              if ! grep -qF '{{{safeDomain}}}' "$CADDYFILE_SRC"; then
                                printf '%s' '{{{caddyBlockB64}}}' | base64 -d | {{{sudo}}}tee -a "$CADDYFILE_SRC" >/dev/null
                              fi
                            else
                              if ! {{{dockerPrefix}}}docker exec {{{caddyContainer}}} grep -qF '{{{safeDomain}}}' /etc/caddy/Caddyfile 2>/dev/null; then
                                printf '%s' '{{{caddyBlockB64}}}' | base64 -d | {{{dockerPrefix}}}docker exec -i {{{caddyContainer}}} sh -c 'cat >> /etc/caddy/Caddyfile'
                              fi
                            fi
                            {{{dockerPrefix}}}docker exec {{{caddyContainer}}} caddy reload --config /etc/caddy/Caddyfile
                            """;

                        var caddyReload = await ssh.RunCommandAsync(server, updateCaddyCmd, ct);
                        AppendCommandOutput(logs, caddyReload);
                        if (caddyReload.ExitCode != 0)
                        {
                            var err = !string.IsNullOrWhiteSpace(caddyReload.StdErr)
                                ? $"Caddy reload failed: {caddyReload.StdErr.Trim()}"
                                : $"Caddy reload failed (exit {caddyReload.ExitCode}).";
                            await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                            return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                        }
                    }

                    server.CaddyEnabled = true;
                }
                else
                {
                    // No Caddy running yet — deploy SindriLab's managed Caddy Auto-HTTPS container
                    var installPath = AppComposeGenerator.CaddyInstallPath;
                    var composePath = $"{installPath}/docker-compose.yml";
                    var mkdirCmd = isRoot
                        ? $"mkdir -p '{installPath}'"
                        : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{installPath}'";

                    var mkdirRes = await ssh.RunCommandAsync(server, mkdirCmd, ct);
                    if (mkdirRes.ExitCode != 0)
                    {
                        var err = $"Failed to create {installPath}: {mkdirRes.StdErr.Trim()}";
                        await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                    }

                    await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateCaddyCompose(), ct);
                    var caddyUp = await ssh.RunCommandAsync(
                        server,
                        $"{dockerPrefix}docker compose --progress plain -f '{composePath}' up -d",
                        ct);
                    AppendCommandOutput(logs, caddyUp);
                    if (caddyUp.ExitCode != 0)
                    {
                        var err = !string.IsNullOrWhiteSpace(caddyUp.StdErr)
                            ? $"Failed to start Caddy Auto-HTTPS: {caddyUp.StdErr.Trim()}"
                            : $"Failed to start Caddy Auto-HTTPS (exit {caddyUp.ExitCode}).";
                        await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, ct);
                        return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                    }

                    server.CaddyEnabled = true;
                }
            }

            server.PanelDomain = domain;
            server.PanelRepoUrl = repoUrl;
            server.PanelBranch = branch;
            await db.SaveChangesAsync(ct);

            var summaryMessage = isSelfUpdate
                ? $"SindriLab Panel image built at {publicUrl}. Restarting container now..."
                : action == "updated"
                    ? $"SindriLab Panel updated and restarted at {publicUrl}."
                    : $"SindriLab Panel deployed and running at {publicUrl}.";

            logs.AppendLine($"==> Done: {summaryMessage}");

            await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Success", logs.ToString(), startedAt, ct);

            if (isSelfUpdate)
            {
                // Launch container swap in a completely isolated transient systemd unit (immune to sshd cgroup
                // teardown, KillUserProcesses=yes, SIGHUP, and SIGPIPE) after a short delay so this HTTP 200
                // response reaches the browser before Docker stops the current sindrilab-panel container.
                var detachedSwapCmd = $$"""
                    if [ -d /run/systemd/system ] && command -v systemd-run >/dev/null 2>&1 && {{sudo}}systemd-run --quiet --collect --unit="sindrilab-redeploy-$(date +%s)" /bin/sh -c 'sleep 2 && docker compose {{composeFiles}} up -d --no-build --force-recreate >/opt/sindrilab/redeploy.log 2>&1' 2>/dev/null; then
                      :
                    elif command -v setsid >/dev/null 2>&1; then
                      setsid sh -c 'trap "" HUP PIPE; sleep 2 && {{dockerPrefix}}docker compose {{composeFiles}} up -d --no-build --force-recreate' </dev/null >/opt/sindrilab/redeploy.log 2>&1 &
                    else
                      nohup sh -c 'trap "" HUP PIPE; sleep 2 && {{dockerPrefix}}docker compose {{composeFiles}} up -d --no-build --force-recreate' </dev/null >/opt/sindrilab/redeploy.log 2>&1 &
                    fi
                    """;
                var swapResult = await ssh.RunCommandAsync(server, detachedSwapCmd, ct);
                if (swapResult.ExitCode != 0)
                {
                    var err = !string.IsNullOrWhiteSpace(swapResult.StdErr)
                        ? $"Failed to schedule panel restart: {swapResult.StdErr.Trim()}"
                        : $"Failed to schedule panel restart (exit {swapResult.ExitCode}).";
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = err, logs = logs.ToString() });
                }
            }

            return Ok(new SelfHostPanelResponse(
                true,
                action,
                domain,
                repoUrl,
                publicUrl,
                branch,
                commitHash,
                summaryMessage,
                logs.ToString(),
                server.CaddyEnabled,
                isSelfUpdate));
        }
        catch (Exception ex)
        {
            logs.AppendLine($"ERROR: {ex.Message}");
            await RecordSelfHostActivityAsync(server, action, domain, branch, commitHash, "Failed", logs.ToString(), startedAt, CancellationToken.None);
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message, logs = logs.ToString() });
        }
    }

    private async Task RecordSelfHostActivityAsync(
        Server server,
        string action,
        string domain,
        string branch,
        string? commitHash,
        string status,
        string logs,
        DateTime startedAt,
        CancellationToken ct)
    {
        try
        {
            var verb = string.Equals(action, "updated", StringComparison.OrdinalIgnoreCase)
                ? "Updated"
                : "Deployed";

            db.DeploymentRecords.Add(new DeploymentRecord
            {
                Id = Guid.NewGuid(),
                WebAppId = null,
                ServerId = server.Id,
                AppName = "SindriLab Panel",
                SourceType = "Git",
                Status = status,
                Branch = branch,
                CommitHash = commitHash,
                CommitMessage = $"{verb} SindriLab Panel at https://{domain}",
                Logs = logs,
                StartedAt = startedAt,
                FinishedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync(ct);
            OverviewController.InvalidateCache(cache, server.OwnerUserId);
        }
        catch
        {
            // Activity logging should not mask the deployment result
        }
    }

    private static void AppendCommandOutput(StringBuilder sb, SshCommandResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.StdOut))
        {
            foreach (var line in result.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!line.StartsWith("===SINDRI_", StringComparison.Ordinal))
                {
                    sb.AppendLine(line);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(result.StdErr))
        {
            sb.AppendLine(result.StdErr.Trim());
        }
    }

    private static string? ExtractPrefixedValue(string output, string prefix)
    {
        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                return line[prefix.Length..].Trim();
            }
        }

        return null;
    }

    private static string BuildSelfHostEnvContent(
        string existingContent,
        string domain,
        string publicUrl,
        SmtpOptions smtp,
        out bool syncedSmtp)
    {
        var updates = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SINDRI_DOMAIN"] = domain,
            ["SINDRI_PUBLIC_URL"] = publicUrl,
        };

        syncedSmtp = false;
        if (!string.IsNullOrWhiteSpace(smtp.FromEmail) || !string.IsNullOrWhiteSpace(smtp.Username))
        {
            syncedSmtp = true;
            if (!string.IsNullOrWhiteSpace(smtp.Host))
            {
                updates["SMTP_HOST"] = smtp.Host.Trim();
            }
            if (smtp.Port > 0)
            {
                updates["SMTP_PORT"] = smtp.Port.ToString(CultureInfo.InvariantCulture);
            }
            updates["SMTP_USE_SSL"] = smtp.UseSsl ? "true" : "false";
            if (!string.IsNullOrWhiteSpace(smtp.Username))
            {
                updates["SMTP_USERNAME"] = smtp.Username.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.Password))
            {
                updates["SMTP_PASSWORD"] = smtp.Password;
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromEmail))
            {
                updates["SMTP_FROM_EMAIL"] = smtp.FromEmail.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromName))
            {
                updates["SMTP_FROM_NAME"] = smtp.FromName.Trim();
            }
        }

        static string FormatEnvLine(string key, string value)
        {
            var sanitized = value.Replace("\r", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal);
            return $"{key}={sanitized}";
        }

        var writtenKeys = new HashSet<string>(StringComparer.Ordinal);
        var resultLines = new List<string>();

        if (!string.IsNullOrEmpty(existingContent))
        {
            foreach (var rawLine in existingContent.Split(['\r', '\n'], StringSplitOptions.None))
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
                {
                    if (resultLines.Count > 0 || !string.IsNullOrEmpty(trimmed))
                    {
                        resultLines.Add(rawLine);
                    }
                    continue;
                }

                var eqIdx = rawLine.IndexOf('=');
                if (eqIdx > 0)
                {
                    var key = rawLine[..eqIdx].Trim();
                    if (updates.TryGetValue(key, out var newValue))
                    {
                        resultLines.Add(FormatEnvLine(key, newValue));
                        writtenKeys.Add(key);
                        continue;
                    }
                }

                resultLines.Add(rawLine);
            }
        }

        while (resultLines.Count > 0 && string.IsNullOrWhiteSpace(resultLines[^1]))
        {
            resultLines.RemoveAt(resultLines.Count - 1);
        }

        foreach (var (key, value) in updates)
        {
            if (!writtenKeys.Contains(key))
            {
                resultLines.Add(FormatEnvLine(key, value));
            }
        }

        return string.Join('\n', resultLines) + "\n";
    }

    private static string EscapeSingleQuotes(string value) =>
        value.Replace("'", "'\\''");

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$", RegexOptions.Compiled)]
    private static partial Regex ValidDomainRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._:/@+-]+$", RegexOptions.Compiled)]
    private static partial Regex ValidGitUrlRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._/-]+$", RegexOptions.Compiled)]
    private static partial Regex ValidBranchRegex();

    private static long ParseMarkerLong(string output, string marker)
    {
        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Trim() == marker)
            {
                var valueLine = reader.ReadLine()?.Trim();
                if (long.TryParse(valueLine, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                {
                    return value;
                }

                break;
            }
        }

        return 0;
    }

    private static string? ExtractSection(string output, string startMarker, string endMarker)
    {
        var startIdx = output.IndexOf(startMarker, StringComparison.Ordinal);
        if (startIdx < 0)
        {
            return null;
        }

        startIdx += startMarker.Length;
        var endIdx = output.IndexOf(endMarker, startIdx, StringComparison.Ordinal);
        var slice = endIdx >= 0 ? output[startIdx..endIdx] : output[startIdx..];
        return slice.Trim();
    }
}
