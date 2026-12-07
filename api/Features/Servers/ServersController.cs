using System.Globalization;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Apps;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers")]
public class ServersController(
    AppDbContext db,
    SecretProtector secretProtector,
    SshClientService ssh,
    ServerSyncService syncService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ServerDto>>> GetAll(CancellationToken ct)
    {
        var servers = await db.Servers
            .OrderBy(s => s.CreatedAt)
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
            CreatedAt = DateTime.UtcNow
        };

        db.Servers.Add(server);
        await db.SaveChangesAsync(ct);

        var dto = ServerDto.FromEntity(server);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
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

        const string metricsCommand = """
            export LC_ALL=C
            read -r _ u1 n1 s1 i1 w1 q1 sq1 st1 _ < /proc/stat
            sleep 0.2
            read -r _ u2 n2 s2 i2 w2 q2 sq2 st2 _ < /proc/stat
            t1=$((u1+n1+s1+i1+w1+q1+sq1+st1))
            t2=$((u2+n2+s2+i2+w2+q2+sq2+st2))
            dt=$((t2-t1))
            di=$(( (i2+w2) - (i1+w1) ))
            if [ "$dt" -gt 0 ]; then
              cpu=$(awk -v dt="$dt" -v di="$di" 'BEGIN { printf "%.1f", (dt - di) * 100 / dt }')
            else
              cpu="0.0"
            fi
            echo "CPU_PERCENT=$cpu"
            echo "CPU_CORES=$(nproc)"
            echo "LOAD_AVG=$(cut -d' ' -f1-3 /proc/loadavg)"
            free -b | awk '/^Mem:/ { avail = ($7 != "" ? $7 : $4); print "RAM_TOTAL=" $2; print "RAM_AVAIL=" avail }'
            df -P -B1 / | awk 'NR==2 { print "DISK_TOTAL=" $(NF-4); print "DISK_USED=" $(NF-3); print "DISK_AVAIL=" $(NF-2) }'
            echo "UPTIME=$(cut -d' ' -f1 /proc/uptime)"
            """;

        try
        {
            var result = await ssh.RunCommandAsync(server, metricsCommand, ct);
            if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.StdOut))
            {
                var err = string.IsNullOrWhiteSpace(result.StdErr)
                    ? $"Metrics command failed (exit {result.ExitCode})"
                    : result.StdErr.Trim();
                return StatusCode(StatusCodes.Status502BadGateway, new { error = err });
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var reader = new StringReader(result.StdOut);
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) is not null)
            {
                var idx = line.IndexOf('=');
                if (idx > 0)
                {
                    values[line[..idx].Trim()] = line[(idx + 1)..].Trim();
                }
            }

            var cpuPercent = Math.Clamp(ParseDouble(values, "CPU_PERCENT"), 0, 100);
            var cpuCores = Math.Max(1, (int)ParseLong(values, "CPU_CORES"));
            var loadAvg = values.TryGetValue("LOAD_AVG", out var la) ? la : "0.00 0.00 0.00";

            var ramTotal = ParseLong(values, "RAM_TOTAL");
            var ramAvail = ParseLong(values, "RAM_AVAIL");
            var ramUsed = Math.Max(0, ramTotal - ramAvail);
            var ramPercent = ramTotal > 0 ? Math.Round(ramUsed * 100.0 / ramTotal, 1) : 0;

            var diskTotal = ParseLong(values, "DISK_TOTAL");
            var diskUsed = ParseLong(values, "DISK_USED");
            var diskPercent = diskTotal > 0 ? Math.Round(diskUsed * 100.0 / diskTotal, 1) : 0;

            var uptimeSeconds = (long)Math.Floor(ParseDouble(values, "UPTIME"));

            return Ok(new ServerMetricsDto(
                Math.Round(cpuPercent, 1),
                cpuCores,
                loadAvg,
                ramUsed,
                ramTotal,
                Math.Clamp(ramPercent, 0, 100),
                diskUsed,
                diskTotal,
                Math.Clamp(diskPercent, 0, 100),
                Math.Max(0, uptimeSeconds),
                DateTimeOffset.UtcNow));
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

    private static double ParseDouble(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;

    private static long ParseLong(Dictionary<string, string> dict, string key) =>
        dict.TryGetValue(key, out var raw) && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : 0;
}
