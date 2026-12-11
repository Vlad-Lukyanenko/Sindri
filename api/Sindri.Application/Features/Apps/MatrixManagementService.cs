using System.Text;
using Microsoft.EntityFrameworkCore;
using Sindri.Application.Common;

namespace Sindri.Application.Features.Apps;

/// <summary>
/// Orchestrates Matrix (Synapse) management scenarios: user directory, homeserver config,
/// voice &amp; video calls (LiveKit / MatrixRTC) and user creation. All SSH/Docker work is
/// delegated to <see cref="IMatrixHostOperations"/>.
/// </summary>
public sealed class MatrixManagementService(
    AppDbContext db,
    ISecretProtector secretProtector,
    IMatrixHostOperations matrixHost,
    IMemoryCache cache)
{
    private const string DefaultSynapseImage = "matrixdotorg/synapse:latest";

    public async Task<MatrixUsersResponseDto> ListUsersAsync(
        Guid userId, Guid serverId, Guid? appId, CancellationToken ct)
    {
        var server = await RequireDockerServerAsync(userId, serverId, ct);
        try
        {
            var target = await RequireTargetAsync(server, appId, ct);
            var users = (await matrixHost.QueryUsersAsync(server, target.ContainerName, ct))
                .Select(u => new MatrixUserDto(u.Name, u.Admin, u.Deactivated))
                .ToList();

            var serverName = target.ServerName;
            if (string.IsNullOrWhiteSpace(serverName))
            {
                var firstWithDomain = users.FirstOrDefault(u => u.Name.Contains(':'));
                if (firstWithDomain is not null)
                {
                    var colonIdx = firstWithDomain.Name.IndexOf(':');
                    if (colonIdx > 0 && colonIdx + 1 < firstWithDomain.Name.Length)
                    {
                        serverName = firstWithDomain.Name[(colonIdx + 1)..].Trim();
                    }
                }
            }

            var state = await matrixHost.ReadStateAsync(server, target.ContainerName, ct);
            var calls = await matrixHost.GetCallsStatusAsync(server, state.Msc4140Enabled, ct);
            return new MatrixUsersResponseDto(
                serverName,
                target.ContainerName,
                users,
                new MatrixConfigDto(state.SearchAllUsers, state.DisableFederation),
                calls.CallsEnabled,
                calls.CallsStatus);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw new UpstreamException(ex.Message);
        }
    }

    public async Task<MatrixConfigDto> UpdateConfigAsync(
        Guid userId, Guid serverId, Guid? appId, UpdateMatrixConfigRequest request, CancellationToken ct)
    {
        var server = await RequireDockerServerAsync(userId, serverId, ct);
        try
        {
            var target = await RequireTargetAsync(server, appId, ct);
            var startedAt = DateTime.UtcNow;
            var (searchAll, disableFed) = await matrixHost.UpdateHomeserverConfigAsync(
                server, target.ContainerName, request.SearchAllUsers, request.DisableFederation, ct);
            var updated = new MatrixConfigDto(searchAll, disableFed);

            await matrixHost.RestartSynapseContainerAsync(
                server,
                target.ContainerName,
                $"Updated homeserver.yaml, but failed to restart container '{target.ContainerName}'",
                ct);

            var dirLabel = updated.SearchAllUsers ? "ON" : "OFF";
            var privLabel = updated.DisableFederation ? "ON" : "OFF";
            await RecordAsync(userId, serverId, target, "MatrixConfig",
                $"Matrix config: Directory Search {dirLabel}, Private Mode {privLabel}",
                $"Updated /data/homeserver.yaml in '{target.ContainerName}' (search_all_users={updated.SearchAllUsers}, disable_federation={updated.DisableFederation}) and restarted Synapse.",
                startedAt, ct);
            return updated;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw new UpstreamException(ex.Message);
        }
    }

    public async Task<MatrixCallsStatusDto> UpdateCallsAsync(
        Guid userId, Guid serverId, Guid? appId, UpdateMatrixCallsRequest request, CancellationToken ct)
    {
        var server = await RequireDockerServerAsync(userId, serverId, ct);
        try
        {
            var target = await RequireTargetAsync(server, appId, ct);
            var matrixDomain = target.ServerName.Trim();
            if (string.IsNullOrWhiteSpace(matrixDomain) || !WebAppValidators.IsValidDomain(matrixDomain))
            {
                throw new BadRequestException("Could not determine a valid Matrix domain (server_name) for this Synapse instance.");
            }

            var startedAt = DateTime.UtcNow;
            var logs = new StringBuilder();
            var caddyMode = await matrixHost.DetectCaddyModeAsync(server, ct);

            if (request.Enabled)
            {
                await EnableCallsAsync(server, target, matrixDomain, caddyMode, logs, ct);
                await RecordAsync(userId, serverId, target, "MatrixCalls",
                    "Enabled Matrix voice & video calls (LiveKit / MatrixRTC)", logs.ToString().TrimEnd(), startedAt, ct);
                return new MatrixCallsStatusDto(true, "running", "Voice & video calls enabled (LiveKit & MatrixRTC active).");
            }

            await DisableCallsAsync(server, target, matrixDomain, caddyMode, logs, ct);
            await RecordAsync(userId, serverId, target, "MatrixCalls",
                "Disabled Matrix voice & video calls (LiveKit / MatrixRTC)", logs.ToString().TrimEnd(), startedAt, ct);
            return new MatrixCallsStatusDto(false, "not_installed", "Voice & video calls disabled and LiveKit stack removed.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw new UpstreamException(ex.Message);
        }
    }

    public async Task<CreateMatrixUserResponseDto> CreateUserAsync(
        Guid userId, Guid serverId, Guid? appId, CreateMatrixUserRequest request, CancellationToken ct)
    {
        var server = await RequireDockerServerAsync(userId, serverId, ct);

        var username = (request.Username ?? string.Empty).Trim().ToLowerInvariant();
        if (!WebAppValidators.IsValidMatrixUsername(username))
        {
            throw new BadRequestException("Username must be 1–64 characters and contain only lowercase letters, digits, and . _ = - characters.");
        }

        if (!WebAppValidators.IsValidMatrixPassword(request.Password))
        {
            throw new BadRequestException("Password must be between 8 and 256 characters and cannot contain line breaks.");
        }

        try
        {
            var target = await RequireTargetAsync(server, appId, ct);
            var startedAt = DateTime.UtcNow;
            var serverName = target.ServerName;
            var matrixId = string.IsNullOrWhiteSpace(serverName) ? $"@{username}" : $"@{username}:{serverName}";

            var outcome = await matrixHost.RegisterUserAsync(
                server, target.ContainerName, username, request.Password, request.IsAdmin, matrixId, ct);
            if (!outcome.Success)
            {
                if (outcome.AlreadyExists)
                {
                    throw new ConflictException(outcome.Error ?? $"User '{matrixId}' already exists.");
                }

                throw new UpstreamException(outcome.Error ?? $"Failed to create Matrix user '{matrixId}'.");
            }

            await RecordAsync(userId, serverId, target, "MatrixUser",
                $"Created Matrix user {matrixId}{(request.IsAdmin ? " (Admin)" : string.Empty)}",
                $"Created Matrix user '{matrixId}' (admin: {request.IsAdmin}) in container '{target.ContainerName}'.",
                startedAt, ct);

            return new CreateMatrixUserResponseDto(matrixId, username, serverName, request.IsAdmin);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            throw new UpstreamException(ex.Message.Replace(request.Password, "[REDACTED]", StringComparison.Ordinal));
        }
    }

    private async Task EnableCallsAsync(
        Server server, MatrixContainerTarget target, string matrixDomain,
        MatrixCaddyMode caddyMode, StringBuilder logs, CancellationToken ct)
    {
        var dockerNetwork = await matrixHost.ResolveMatrixDockerNetworkAsync(
            server, target.ContainerName, caddyMode.ContainerName, ct);
        logs.AppendLine($"Resolved Matrix container '{target.ContainerName}', domain '{matrixDomain}', network '{dockerNetwork}'.");

        var synapse = await matrixHost.ConfigureSynapseCallsFlagsAsync(server, target.ContainerName, enable: true, ct);
        if (!synapse.Success) throw new UpstreamException(synapse.Error!);
        logs.AppendLine("Updated Synapse /data/homeserver.yaml with MSC3266, MSC4222, MSC4140, and max_event_delay_duration=24h.");

        var provision = await matrixHost.ProvisionMatrixRtcStackAsync(server, matrixDomain, dockerNetwork, caddyMode, ct);
        if (!provision.Success) throw new UpstreamException(provision.Error!);
        logs.AppendLine(provision.ReusedCredentials
            ? "Reusing existing LiveKit credentials from /opt/matrix-rtc/.env."
            : "Generated and persisted LiveKit credentials in /opt/matrix-rtc/.env.");
        logs.AppendLine("Started matrix-livekit and matrix-lk-jwt via /opt/matrix-rtc/docker-compose.yml.");

        if (await matrixHost.AllowMatrixRtcUfwPortsAsync(server, ct))
        {
            logs.AppendLine("Allowed UFW ports 7881/tcp and 50100:50200/udp.");
        }

        var caddy = await matrixHost.ApplyMatrixRtcCaddyConfigAsync(server, caddyMode, target, matrixDomain, enable: true, ct);
        if (!caddy.Success) throw new UpstreamException(caddy.Error!);
        logs.AppendLine(caddy.Summary);

        await matrixHost.RestartSynapseContainerAsync(
            server, target.ContainerName, $"Failed to restart Matrix container '{target.ContainerName}'", ct);
        logs.AppendLine($"Restarted Matrix container '{target.ContainerName}'.");
    }

    private async Task DisableCallsAsync(
        Server server, MatrixContainerTarget target, string matrixDomain,
        MatrixCaddyMode caddyMode, StringBuilder logs, CancellationToken ct)
    {
        var down = await matrixHost.TearDownMatrixRtcStackAsync(server, ct);
        if (!down.Success) throw new UpstreamException(down.Error!);
        logs.AppendLine("Stopped and removed matrix-livekit and matrix-lk-jwt stack.");

        var caddy = await matrixHost.ApplyMatrixRtcCaddyConfigAsync(server, caddyMode, target, matrixDomain, enable: false, ct);
        if (!caddy.Success) throw new UpstreamException(caddy.Error!);
        logs.AppendLine(caddy.Summary);

        var synapse = await matrixHost.ConfigureSynapseCallsFlagsAsync(server, target.ContainerName, enable: false, ct);
        if (!synapse.Success) throw new UpstreamException(synapse.Error!);
        logs.AppendLine("Removed MatrixRTC MSC flags from Synapse /data/homeserver.yaml.");

        await matrixHost.RestartSynapseContainerAsync(
            server, target.ContainerName, $"Failed to restart Matrix container '{target.ContainerName}'", ct);
        logs.AppendLine($"Restarted Matrix container '{target.ContainerName}'.");
    }

    private async Task<Server> RequireDockerServerAsync(Guid userId, Guid serverId, CancellationToken ct)
    {
        var server = await AppValidationHelper.RequireOwnedServerAsync(db, serverId, userId, ct);
        if (!server.DockerInstalled)
        {
            throw new BadRequestException("Docker is not installed on this server.");
        }

        return server;
    }

    private async Task<MatrixContainerTarget> RequireTargetAsync(Server server, Guid? appId, CancellationToken ct) =>
        await ResolveTargetAsync(server, appId, ct)
        ?? throw new NotFoundException("No running Matrix (Synapse) container was found on this server.");

    private async Task<MatrixContainerTarget?> ResolveTargetAsync(Server server, Guid? appId, CancellationToken ct)
    {
        WebApp? matrixApp;
        if (appId.HasValue)
        {
            matrixApp = await db.WebApps
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == appId.Value && a.ServerId == server.Id, ct);
        }
        else
        {
            matrixApp = await db.WebApps
                .AsNoTracking()
                .Where(a => a.ServerId == server.Id &&
                    ((a.SourceType == "Catalog" && a.TemplateId == AppCatalogRegistry.MatrixTemplateId) ||
                     (a.DockerImage != null && a.DockerImage.Contains("synapse"))))
                .OrderByDescending(a => a.CreatedAt)
                .FirstOrDefaultAsync(ct);
        }

        var containerName = await matrixHost.ResolveRunningSynapseContainerAsync(server, matrixApp?.Name, ct);
        if (containerName is null)
        {
            return null;
        }

        var serverName = matrixApp?.Domain?.Trim();
        if (string.IsNullOrWhiteSpace(serverName) && matrixApp is not null)
        {
            var env = secretProtector.UnprotectOptional(matrixApp.EncryptedEnvVars);
            serverName = AppCatalogRegistry.GetEnvVar(env, "SYNAPSE_SERVER_NAME")?.Trim();
        }

        if (string.IsNullOrWhiteSpace(serverName))
        {
            serverName = await matrixHost.ReadServerNameFromHomeserverAsync(server, containerName, ct);
        }

        return new MatrixContainerTarget(matrixApp, containerName, serverName ?? string.Empty);
    }

    private async Task RecordAsync(
        Guid userId, Guid serverId, MatrixContainerTarget target, string sourceType,
        string message, string logs, DateTime startedAt, CancellationToken ct)
    {
        db.DeploymentRecords.Add(new DeploymentRecord
        {
            Id = Guid.NewGuid(),
            WebAppId = target.App?.Id,
            ServerId = serverId,
            AppName = target.App?.Name ?? target.ContainerName,
            SourceType = sourceType,
            CatalogImage = target.App?.DockerImage ?? DefaultSynapseImage,
            Status = "Success",
            Branch = null,
            CommitHash = null,
            CommitMessage = message,
            Logs = logs,
            StartedAt = startedAt,
            FinishedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        OverviewCache.Invalidate(cache, userId);
    }
}
