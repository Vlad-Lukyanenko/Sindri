using System.Globalization;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Overview;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers")]
public class ServersController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    ServerSyncService syncService,
    IMemoryCache cache) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ServerDto>>> GetAll(CancellationToken ct)
    {
        var servers = await db.Servers
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        return servers.Select(ServerDto.FromEntity).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ServerDto>> GetById(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        return ServerDto.FromEntity(server);
    }

    [HttpPost]
    public async Task<ActionResult<ServerDto>> Create([FromBody] CreateServerRequest request, CancellationToken ct)
    {
        var maxSortOrder = await db.Servers.MaxAsync(s => (int?)s.SortOrder, ct);
        var nextSortOrder = (maxSortOrder ?? -1) + 1;

        var server = new Server
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Host = request.Host.Trim(),
            Port = request.Port <= 0 ? 22 : request.Port,
            Username = request.Username.Trim(),
            EncryptedPrivateKey = secretProtector.Protect(request.PrivateKey.Trim()),
            EncryptedPassphrase = secretProtector.ProtectOptional(request.Passphrase),
            DockerInstalled = false,
            SortOrder = nextSortOrder,
            CreatedAt = DateTime.UtcNow
        };

        db.Servers.Add(server);
        await db.SaveChangesAsync(ct);
        cache.Remove(OverviewController.CacheKey);

        var dto = ServerDto.FromEntity(server);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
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

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var serversById = await db.Servers
            .Where(s => request.OrderedIds.Contains(s.Id))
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

        cache.Remove(OverviewController.CacheKey);

        return Ok(new { success = true });
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ServerDto>> Update(Guid id, [FromBody] UpdateServerRequest request, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        server.Name = request.Name.Trim();
        server.Host = request.Host.Trim();
        server.Port = request.Port <= 0 ? 22 : request.Port;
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

        await db.SaveChangesAsync(ct);
        return ServerDto.FromEntity(server);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        db.Servers.Remove(server);
        await db.SaveChangesAsync(ct);
        cache.Remove(OverviewController.CacheKey);
        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    public async Task<ActionResult<TestConnectionResponse>> TestConnection(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            var osCmd = "if [ -f /etc/os-release ]; then . /etc/os-release && echo \"$PRETTY_NAME\"; else uname -sr; fi";
            var osResult = await ssh.RunCommandAsync(server, osCmd, ct);
            var osInfo = osResult.StdOut.Trim();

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

            server.OsInfo = string.IsNullOrWhiteSpace(osInfo) ? null : osInfo;
            server.DockerInstalled = dockerInstalled;
            server.CaddyEnabled = caddyEnabled;
            await db.SaveChangesAsync(ct);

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
                syncResult.ImportedAppsCount));
        }
        catch (Exception ex)
        {
            return Ok(new TestConnectionResponse(false, ex.Message, server.OsInfo, server.DockerInstalled, server.CaddyEnabled));
        }
    }

    [HttpPost("{id:guid}/sync")]
    public async Task<ActionResult<ServerSyncResult>> SyncResources(Guid id, CancellationToken ct)
    {
        var serverExists = await db.Servers.AnyAsync(s => s.Id == id, ct);
        if (!serverExists)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            var result = await syncService.SyncServerResourcesAsync(id, ct);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/caddy/enable")]
    public async Task<ActionResult<ServerDto>> EnableCaddy(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (!server.DockerInstalled)
        {
            return BadRequest(new { error = "Docker must be installed before enabling Caddy Auto-HTTPS." });
        }

        try
        {
            var prefix = DockerCommandService.DockerPrefix(server);
            var netResult = await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);
            if (netResult.ExitCode != 0)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Failed to ensure Docker network: {netResult.StdErr.Trim()}" });
            }

            var installPath = AppComposeGenerator.CaddyInstallPath;
            var composePath = $"{installPath}/docker-compose.yml";
            var isRoot = string.Equals(server.Username, "root", StringComparison.Ordinal);
            var safeUser = server.Username.Replace("'", "'\\''");
            var mkdirCmd = isRoot
                ? $"mkdir -p '{installPath}'"
                : $"sudo -n mkdir -p '{installPath}' && sudo -n chown -R '{safeUser}':'{safeUser}' '{installPath}'";

            var mkdirResult = await ssh.RunCommandAsync(server, mkdirCmd, ct);
            if (mkdirResult.ExitCode != 0)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Failed to create {installPath}: {mkdirResult.StdErr.Trim()}" });
            }

            await ssh.WriteFileAsync(server, composePath, AppComposeGenerator.GenerateCaddyCompose(), ct);

            var upCmd = $"{prefix}docker compose --progress plain -f '{composePath}' up -d";
            var upResult = await ssh.RunCommandAsync(server, upCmd, ct);
            if (upResult.ExitCode != 0)
            {
                var err = string.IsNullOrWhiteSpace(upResult.StdErr)
                    ? $"Caddy startup failed (exit {upResult.ExitCode})"
                    : upResult.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            // If sindri-vpn-net already exists, attach Caddy so optional custom domains for VPN-private apps (e.g. AdGuard Home) can route cleanly
            await ssh.RunCommandAsync(
                server,
                $"if {prefix}docker network inspect {AppComposeGenerator.VpnNetworkName} >/dev/null 2>&1; then {AppComposeGenerator.BuildConnectCaddyToVpnNetworkCommand(prefix)}; fi",
                ct);

            server.CaddyEnabled = true;
            await db.SaveChangesAsync(ct);

            return Ok(ServerDto.FromEntity(server));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpGet("{id:guid}/metrics")]
    public async Task<ActionResult<ServerMetricsDto>> GetMetrics(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            var collected = await ServerMetricsCollector.CollectAsync(ssh, server, ct);
            return Ok(collected.Metrics);
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = ex.Message });
        }
    }

    [HttpPost("{id:guid}/docker/prune")]
    public async Task<ActionResult<DockerPruneResultDto>> PruneDocker(Guid id, CancellationToken ct)
    {
        var server = await db.Servers.FindAsync([id], ct);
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

        try
        {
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
