using System.Globalization;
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
    IMemoryCache cache,
    IAuditService audit,
    ServerRegistrationLock registrationLock,
    CheckServerIdentityHandler serverIdentity,
    PanelSourceHandler panelSources,
    RedeployPanelHandler redeployPanel) : ControllerBase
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

        return await panelSources.DescribeAsync(servers, ct);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ServerDto>> GetById(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        return ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct));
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

        var dto = ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct));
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

        return ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct));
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

        return Ok(ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct)));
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
            server.IsPanelHost = dockerInstalled && await PanelHostDetector.DetectAsync(ssh, server, ct);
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
            return Ok(ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct)));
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
        return Ok(ServerDto.FromEntity(server, await panelSources.DescribeAsync(server, ct)));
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
