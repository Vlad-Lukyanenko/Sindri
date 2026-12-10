using System.Globalization;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Servers;

[Authorize]
[ApiController]
[Route("api/servers/{id:guid}/hardening")]
public class ServerHardeningController(
    AppDbContext db,
    SshClientService ssh,
    HostGuardService hostGuard,
    ServerSetupService setup,
    IAuditService auditService) : ControllerBase
{
    private const long MinRecommendedSwapBytes = 512L * 1024 * 1024;
    private const long BytesPerGb = 1024L * 1024 * 1024;

    private Task<Server?> FindOwnedServerAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return db.Servers.FirstOrDefaultAsync(s => s.Id == id && s.OwnerUserId == userId, ct);
    }

    private async Task EnsureHostAllowedAsync(Server server, CancellationToken ct)
    {
        var isAdmin = User.IsAdmin();
        await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
        await hostGuard.EnsureRemoteMachineAllowedAsync(ssh, server, isAdmin, ct);
    }

    [HttpGet("audit")]
    public async Task<ActionResult<ServerHardeningAuditDto>> Audit(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        try
        {
            await EnsureHostAllowedAsync(server, ct);
            var audit = await RunAuditAsync(server, ct);
            return Ok(audit);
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

    [HttpPost("swap")]
    public async Task<ActionResult<HardeningActionResultDto>> CreateSwap(
        Guid id,
        [FromBody] CreateSwapRequest? request,
        CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var sizeGb = request?.SizeGb ?? 2;
        if (sizeGb < 1 || sizeGb > 16)
        {
            return BadRequest(new { error = "Swap size must be between 1 and 16 GB." });
        }

        try
        {
            await EnsureHostAllowedAsync(server, ct);
            var result = await setup.ConfigureSwapAsync(server, sizeGb, automatic: false, ct);
            if (result.Skipped)
            {
                return BadRequest(new { error = result.Message });
            }

            await auditService.LogAsync(new AuditEvent(
                AuditCategories.Server,
                AuditActions.ServerHardeningSwap,
                AuditTargetTypes.Server,
                server.Id.ToString(),
                server.Name,
                $"{sizeGb} GB swap file created."));

            var audit = await RunAuditAsync(server, ct);
            return Ok(new HardeningActionResultDto(
                true,
                $"Created and enabled {sizeGb} GB swap file with vm.swappiness=10.",
                result.Output,
                audit));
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

    [HttpPost("ssh-disable-password")]
    public async Task<ActionResult<HardeningActionResultDto>> DisableSshPasswordAuth(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (string.IsNullOrWhiteSpace(server.EncryptedPrivateKey))
        {
            return BadRequest(new
            {
                error = "Refusing to disable SSH password authentication: this server is not configured with an SSH key in SindriLab."
            });
        }

        var sudo = SudoPrefix(server);

        try
        {
            await EnsureHostAllowedAsync(server, ct);
            const string keysCheckCmd = """
                if [ -s "$HOME/.ssh/authorized_keys" ] && grep -qE '^[[:space:]]*[^#[:space:]]' "$HOME/.ssh/authorized_keys"; then
                  echo 1
                else
                  echo 0
                fi
                """;

            var keysCheck = await ssh.RunCommandAsync(server, keysCheckCmd, ct);
            if (keysCheck.StdOut.Trim() != "1")
            {
                return BadRequest(new
                {
                    error = "Refusing to disable SSH password authentication: ~/.ssh/authorized_keys is missing or empty."
                });
            }

            var disableCmd = $"""
                export LC_ALL=C
                set -e
                {sudo}mkdir -p /etc/ssh/sshd_config.d
                {sudo}rm -f /etc/ssh/sshd_config.d/99-sindri-hardening.conf
                printf 'PasswordAuthentication no\nKbdInteractiveAuthentication no\n' | {sudo}tee /etc/ssh/sshd_config.d/00-sindri-hardening.conf >/dev/null
                if ! {sudo}sshd -t; then
                  {sudo}rm -f /etc/ssh/sshd_config.d/00-sindri-hardening.conf
                  echo "sshd syntax validation failed; reverted /etc/ssh/sshd_config.d/00-sindri-hardening.conf." >&2
                  exit 1
                fi
                {sudo}systemctl reload ssh || {sudo}systemctl reload sshd
                """;

            var result = await ssh.RunCommandAsync(server, disableCmd, ct);
            if (result.ExitCode != 0)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = FormatCommandError("Failed to disable SSH password auth", result) });
            }

            await auditService.LogAsync(new AuditEvent(
                AuditCategories.Server,
                AuditActions.ServerHardeningSshPassword,
                AuditTargetTypes.Server,
                server.Id.ToString(),
                server.Name,
                "SSH password authentication disabled."));

            var audit = await RunAuditAsync(server, ct);
            return Ok(new HardeningActionResultDto(
                true,
                "Disabled SSH password authentication and reloaded sshd.",
                CombineOutput(result),
                audit));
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

    [HttpPost("ufw")]
    public async Task<ActionResult<HardeningActionResultDto>> EnableUfw(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        if (server.Port < 1 || server.Port > 65535)
        {
            return BadRequest(new { error = $"Invalid SSH port ({server.Port})." });
        }

        try
        {
            await EnsureHostAllowedAsync(server, ct);
            var result = await setup.EnableUfwAsync(server, ct);

            await auditService.LogAsync(new AuditEvent(
                AuditCategories.Firewall,
                AuditActions.FirewallEnable,
                AuditTargetTypes.Firewall,
                server.Id.ToString(),
                server.Name,
                $"UFW enabled; allowed {server.Port}/tcp, 80/tcp, 443/tcp"));

            var audit = await RunAuditAsync(server, ct);
            return Ok(new HardeningActionResultDto(
                true,
                $"UFW enabled with ports {server.Port}/tcp, 80/tcp, and 443/tcp allowed.",
                CombineOutput(result),
                audit));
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

    [HttpPost("fail2ban")]
    public async Task<ActionResult<HardeningActionResultDto>> InstallFail2ban(Guid id, CancellationToken ct)
    {
        var server = await FindOwnedServerAsync(id, ct);
        if (server is null)
        {
            return NotFound(new { error = "Server not found." });
        }

        var sudo = SudoPrefix(server);

        try
        {
            await EnsureHostAllowedAsync(server, ct);
            var f2bCmd = $"""
                export LC_ALL=C
                set -e
                {sudo}apt-get update
                {sudo}DEBIAN_FRONTEND=noninteractive apt-get install -y fail2ban
                {sudo}systemctl enable --now fail2ban
                """;

            var result = await ssh.RunCommandAsync(server, f2bCmd, ct);
            if (result.ExitCode != 0)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new { error = FormatCommandError("Failed to install Fail2ban", result) });
            }

            await auditService.LogAsync(new AuditEvent(
                AuditCategories.Server,
                AuditActions.ServerHardeningFail2ban,
                AuditTargetTypes.Server,
                server.Id.ToString(),
                server.Name,
                "Fail2ban installed and enabled."));

            var audit = await RunAuditAsync(server, ct);
            return Ok(new HardeningActionResultDto(
                true,
                "Fail2ban installed and active.",
                CombineOutput(result),
                audit));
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

    private async Task<ServerHardeningAuditDto> RunAuditAsync(Server server, CancellationToken ct)
    {
        var sudo = SudoPrefix(server);
        var auditCmd = $$"""
            export LC_ALL=C
            echo "===SWAP_BYTES==="
            free -b | awk '/^Swap:/ {print $2}'
            echo "===SWAPFILE_EXISTS==="
            if [ -e /swapfile ]; then echo 1; else echo 0; fi
            echo "===DISK_AVAIL==="
            df -P -B1 / | awk 'NR==2 {print $(NF-2)}'
            echo "===SSHD_PASSWORD_AUTH==="
            {{sudo}}sshd -T 2>/dev/null | grep -i '^passwordauthentication ' | head -n 1 || true
            echo "===HAS_AUTH_KEYS==="
            if [ -s "$HOME/.ssh/authorized_keys" ] && grep -qE '^[[:space:]]*[^#[:space:]]' "$HOME/.ssh/authorized_keys"; then echo 1; else echo 0; fi
            echo "===UFW_INSTALLED==="
            if command -v ufw >/dev/null 2>&1; then echo 1; else echo 0; fi
            echo "===UFW_STATUS==="
            if command -v ufw >/dev/null 2>&1; then {{sudo}}ufw status 2>&1 || true; fi
            echo "===FAIL2BAN==="
            systemctl is-active fail2ban 2>/dev/null || true
            echo "===END==="
            """;

        var result = await ssh.RunCommandAsync(server, auditCmd, ct);
        if (result.ExitCode != 0 && string.IsNullOrWhiteSpace(result.StdOut))
        {
            throw new InvalidOperationException(FormatCommandError("Hardening audit failed", result));
        }

        var output = result.StdOut;

        // 1. Swap
        var swapTotalBytes = ParseSectionLong(output, "===SWAP_BYTES===");
        var swapfileExists = ParseSectionFirstLine(output, "===SWAPFILE_EXISTS===") == "1";
        var diskAvailBytes = ParseSectionLong(output, "===DISK_AVAIL===");
        var swapOk = swapTotalBytes >= MinRecommendedSwapBytes;

        string swapDetails;
        bool swapCanAutoFix = false;
        string? swapBlockedReason = null;

        if (swapOk)
        {
            swapDetails = $"{FormatBytes(swapTotalBytes)} active";
        }
        else
        {
            swapDetails = swapTotalBytes == 0
                ? "No swap configured"
                : $"{FormatBytes(swapTotalBytes)} active (< 512 MB recommended)";

            if (swapTotalBytes > 0)
            {
                swapBlockedReason = "Swap is already configured; resize manually if needed.";
            }
            else if (swapfileExists)
            {
                swapBlockedReason = "/swapfile already exists on disk.";
            }
            else if (diskAvailBytes < 3L * BytesPerGb)
            {
                swapBlockedReason = $"Need at least 3.0 GB free on / ({FormatBytes(diskAvailBytes)} available).";
            }
            else
            {
                swapCanAutoFix = true;
            }
        }

        var swapItem = new SwapAuditItemDto(
            swapOk ? "ok" : "warning",
            swapDetails,
            swapCanAutoFix,
            swapTotalBytes,
            diskAvailBytes,
            swapBlockedReason);

        // 2. SSH Password Auth
        var sshdLine = ParseSectionFirstLine(output, "===SSHD_PASSWORD_AUTH===");
        var hasAuthorizedKeys = ParseSectionFirstLine(output, "===HAS_AUTH_KEYS===") == "1";
        var usesSshKey = !string.IsNullOrWhiteSpace(server.EncryptedPrivateKey);
        var sshPasswordDisabled = sshdLine.Equals("passwordauthentication no", StringComparison.OrdinalIgnoreCase);

        string sshDetails;
        if (sshPasswordDisabled)
        {
            sshDetails = "Password authentication disabled (key-only)";
        }
        else if (sshdLine.Equals("passwordauthentication yes", StringComparison.OrdinalIgnoreCase))
        {
            sshDetails = "Password authentication is enabled";
        }
        else
        {
            sshDetails = "Unable to verify effective sshd config (requires passwordless sudo)";
        }

        bool sshCanAutoFix = false;
        string? sshBlockedReason = null;
        if (!sshPasswordDisabled)
        {
            if (!usesSshKey)
            {
                sshBlockedReason = "Server is not configured with an SSH key in SindriLab.";
            }
            else if (!hasAuthorizedKeys)
            {
                sshBlockedReason = "~/.ssh/authorized_keys is missing or empty.";
            }
            else
            {
                sshCanAutoFix = true;
            }
        }

        var sshItem = new SshPasswordAuthAuditItemDto(
            sshPasswordDisabled ? "ok" : "warning",
            sshDetails,
            sshCanAutoFix,
            hasAuthorizedKeys,
            usesSshKey,
            sshBlockedReason);

        // 3. UFW Firewall
        var ufwInstalled = ParseSectionFirstLine(output, "===UFW_INSTALLED===") == "1";
        var ufwRaw = ExtractSection(output, "===UFW_STATUS===", "===FAIL2BAN===") ?? string.Empty;
        var ufwActive = ufwInstalled && ufwRaw.Contains("Status: active", StringComparison.OrdinalIgnoreCase);
        var ufwRules = ParseUfwRules(ufwRaw);

        string ufwDetails;
        if (!ufwInstalled)
        {
            ufwDetails = "UFW is not installed";
        }
        else if (ufwActive)
        {
            ufwDetails = ufwRules.Count > 0
                ? $"Active ({ufwRules.Count} {(ufwRules.Count == 1 ? "rule" : "rules")})"
                : "Active";
        }
        else if (ufwRaw.Contains("Status: inactive", StringComparison.OrdinalIgnoreCase))
        {
            ufwDetails = "UFW is installed but inactive";
        }
        else
        {
            ufwDetails = "UFW is inactive or requires passwordless sudo";
        }

        var ufwItem = new UfwAuditItemDto(
            ufwActive ? "ok" : "warning",
            ufwDetails,
            !ufwActive,
            ufwInstalled,
            server.Port,
            ufwRules);

        // 4. Fail2ban
        var f2bRaw = ParseSectionFirstLine(output, "===FAIL2BAN===");
        var f2bActive = f2bRaw.Equals("active", StringComparison.OrdinalIgnoreCase);
        var f2bDetails = f2bActive
            ? "Active and monitoring SSH"
            : string.IsNullOrWhiteSpace(f2bRaw)
                ? "Not installed or stopped"
                : $"Service status: {f2bRaw}";

        var f2bItem = new Fail2banAuditItemDto(
            f2bActive ? "ok" : "warning",
            f2bDetails,
            !f2bActive);

        var warningsCount =
            (swapItem.Status == "ok" ? 0 : 1) +
            (sshItem.Status == "ok" ? 0 : 1) +
            (ufwItem.Status == "ok" ? 0 : 1) +
            (f2bItem.Status == "ok" ? 0 : 1);

        return new ServerHardeningAuditDto(
            swapItem,
            sshItem,
            ufwItem,
            f2bItem,
            warningsCount,
            DateTimeOffset.UtcNow);
    }

    private static string SudoPrefix(Server server) =>
        string.Equals(server.Username, "root", StringComparison.Ordinal) ? "" : "sudo -n ";

    private static List<string> ParseUfwRules(string ufwOutput)
    {
        var rules = new List<string>();
        if (string.IsNullOrWhiteSpace(ufwOutput))
        {
            return rules;
        }

        using var reader = new StringReader(ufwOutput);
        string? line;
        var inRulesSection = false;

        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (!inRulesSection)
            {
                if (trimmed.StartsWith("--", StringComparison.Ordinal))
                {
                    inRulesSection = true;
                }
                continue;
            }

            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                // Collapse repeated spaces for compact UI badges
                var compact = string.Join(' ', trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                rules.Add(compact);
            }
        }

        return rules;
    }

    private static string ParseSectionFirstLine(string output, string marker)
    {
        using var reader = new StringReader(output);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Trim() == marker)
            {
                var next = reader.ReadLine()?.Trim() ?? string.Empty;
                return next.StartsWith("===", StringComparison.Ordinal) ? string.Empty : next;
            }
        }

        return string.Empty;
    }

    private static long ParseSectionLong(string output, string marker)
    {
        var raw = ParseSectionFirstLine(output, marker);
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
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

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }

        return $"{(value >= 100 ? value.ToString("0", CultureInfo.InvariantCulture) : value.ToString("0.0", CultureInfo.InvariantCulture))} {units[idx]}";
    }

    private static string FormatCommandError(string fallback, SshCommandResult result)
    {
        if (!string.IsNullOrWhiteSpace(result.StdErr))
        {
            return result.StdErr.Trim();
        }

        if (!string.IsNullOrWhiteSpace(result.StdOut))
        {
            return result.StdOut.Trim();
        }

        return $"{fallback} (exit {result.ExitCode}).";
    }

    private static string CombineOutput(SshCommandResult result)
    {
        var parts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(result.StdOut)) parts.Add(result.StdOut.Trim());
        if (!string.IsNullOrWhiteSpace(result.StdErr)) parts.Add(result.StdErr.Trim());
        return string.Join("\n", parts);
    }
}
