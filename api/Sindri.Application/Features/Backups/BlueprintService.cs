using System.Text;
using System.Text.Json;
using Sindri.Application.Common;
using Sindri.Application.Features.Apps;
using Sindri.Application.Features.Auth;
using Sindri.Application.Features.Servers;
using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Backups;

/// <summary>
/// Builds, previews and imports the versioned <c>sindri-blueprint.json</c> infrastructure
/// snapshot. Blueprint documents contain decrypted secrets and must never be logged,
/// cached or returned from preview endpoints.
/// </summary>
public sealed class BlueprintService(
    AppDbContext db,
    ISshRunner ssh,
    SecretProtector secretProtector,
    AppStackInspector inspector,
    HostGuardService hostGuard,
    AppBackupRestoreService restoreService,
    ServerRegistrationLock registrationLock,
    PanelSourceSettings panelSource,
    ILogger<BlueprintService> logger)
{
    public const int MaxDocumentBytes = 32 * 1024 * 1024; // 32 MiB
    public const int MaxServers = 500;
    public const int MaxAppsPerServer = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    // ------------------------------------------------------------------ export
    public async Task<BlueprintDocument> BuildDocumentAsync(Guid userId, bool isAdmin, CancellationToken ct)
    {
        var servers = await db.Servers
            .AsNoTracking()
            .Where(s => s.OwnerUserId == userId)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedAt)
            .ToListAsync(ct);

        var policies = await db.AppBackupPolicies
            .AsNoTracking()
            .Where(p => p.App.Server.OwnerUserId == userId)
            .ToDictionaryAsync(p => p.AppId, ct);

        var destinations = await db.BackupDestinations
            .AsNoTracking()
            .Where(d => d.OwnerUserId == userId)
            .ToDictionaryAsync(d => d.Id, d => d.Name, ct);

        var result = new List<BlueprintServer>();
        foreach (var server in servers.Take(MaxServers))
        {
            if (!isAdmin)
            {
                await hostGuard.EnsureAllowedHostAsync(server.Host, isAdmin, ct);
            }

            var apps = await db.WebApps
                .AsNoTracking()
                .Where(a => a.ServerId == server.Id)
                .OrderBy(a => a.Name)
                .Take(MaxAppsPerServer)
                .ToListAsync(ct);

            var blueprintApps = new List<BlueprintApp>();
            foreach (var app in apps)
            {
                var extraPorts = AppCatalogRegistry.ParseExtraPorts(app.ExtraPortsJson)
                    .Select(p => new BlueprintExtraPort(p.HostPort, p.InternalPort, p.Protocol))
                    .ToList();

                BlueprintBackupPolicy? policy = null;
                if (policies.TryGetValue(app.Id, out var p))
                {
                    List<Guid> ids = [];
                    try
                    {
                        ids = JsonSerializer.Deserialize<List<Guid>>(p.DestinationIdsJson, Json) ?? [];
                    }
                    catch
                    {
                        ids = [];
                    }

                    var names = ids.Where(destinations.ContainsKey).Select(id => destinations[id]).ToList();
                    policy = new BlueprintBackupPolicy(
                        p.Enabled, p.CronExpression, p.RetentionCount,
                        p.IncludeDatabaseDump, p.IncludeVolumes, names);
                }

                var images = new List<BlueprintImage>();
                string composeContent = app.ComposeContent ?? string.Empty;
                string envContent = secretProtector.UnprotectOptional(app.EncryptedEnvVars) ?? string.Empty;
                string? overrideContent = null;

                try
                {
                    var inspection = await inspector.InspectAsync(server, app, ct);
                    composeContent = inspection.ComposeContent ?? composeContent;
                    envContent = inspection.EnvContent ?? envContent;
                    overrideContent = inspection.RoutingOverrideContent;

                    images = inspection.Containers
                        .Select(c => new BlueprintImage(c.ComposeService, c.Name, c.ImageReference, c.ImageId, c.RepoDigests))
                        .ToList();
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Partial stack inspection during blueprint export for {App}", app.Name);
                }

                blueprintApps.Add(new BlueprintApp(
                    app.Id.ToString(),
                    app.Name,
                    string.IsNullOrWhiteSpace(app.SourceType) ? "Git" : app.SourceType,
                    app.TemplateId,
                    app.DockerImage,
                    app.RepoUrl,
                    app.Branch,
                    secretProtector.UnprotectOptional(app.EncryptedGitToken),
                    app.DockerfilePath,
                    app.DeploymentMode.ToString(),
                    app.ComposeFilePath,
                    string.IsNullOrWhiteSpace(composeContent) ? null : composeContent,
                    app.TargetServiceName,
                    app.InternalPort,
                    app.Domain,
                    app.HostPort,
                    extraPorts,
                    envContent,
                    overrideContent,
                    app.CurrentCommitHash,
                    app.PreviousCommitHash,
                    images,
                    policy));
            }

            var (panelRepoUrl, panelBranch) = panelSource.ReadStored(server);
            result.Add(new BlueprintServer(
                server.Id.ToString(),
                server.Name,
                server.Host,
                server.Port,
                server.Username,
                secretProtector.UnprotectOptional(server.EncryptedPrivateKey),
                secretProtector.UnprotectOptional(server.EncryptedPassphrase),
                server.DockerInstalled,
                server.CaddyEnabled,
                server.IsMonitoringEnabled,
                server.OsInfo,
                server.Architecture,
                server.SortOrder,
                server.PanelDomain,
                panelRepoUrl,
                panelBranch,
                blueprintApps));
        }

        return new BlueprintDocument(BlueprintCrypto.CurrentSchemaVersion, DateTime.UtcNow.ToString("o"), result);
    }

    public static string SerializeDocument(BlueprintDocument doc) =>
        JsonSerializer.Serialize(doc, Json);

    public static string EncryptDocument(BlueprintDocument doc, string? passphrase)
    {
        if (BlueprintCrypto.ValidatePassphrase(passphrase) is { } err)
        {
            throw new BadRequestException(err);
        }

        var json = SerializeDocument(doc);
        return BlueprintCrypto.Encrypt(json, passphrase!.Trim());
    }

    // --------------------------------------------------------------- parse helpers
    public static BlueprintDocument Parse(string content, string? passphrase)
    {
        string json;
        if (BlueprintCrypto.LooksEncrypted(content))
        {
            if (string.IsNullOrWhiteSpace(passphrase))
            {
                throw new InvalidOperationException("This blueprint is encrypted; provide its passphrase.");
            }

            json = BlueprintCrypto.Decrypt(content, passphrase);
        }
        else
        {
            json = content;
        }

        var doc = JsonSerializer.Deserialize<BlueprintDocument>(json, Json)
            ?? throw new InvalidOperationException("The blueprint file is empty or invalid.");

        if (doc.SchemaVersion != BlueprintCrypto.CurrentSchemaVersion)
        {
            throw new InvalidOperationException($"Unsupported blueprint schema version {doc.SchemaVersion}.");
        }

        if (doc.Servers.Count > MaxServers)
        {
            throw new InvalidOperationException($"Too many servers in the blueprint (max {MaxServers}).");
        }

        return doc;
    }

    // ------------------------------------------------------------------ preview
    public async Task<BlueprintPreviewDto> PreviewAsync(
        string content, string? passphrase, Guid userId, CancellationToken ct)
    {
        if (Encoding.UTF8.GetByteCount(content) > BlueprintService.MaxDocumentBytes)
        {
            throw new InvalidOperationException("The blueprint file is too large.");
        }

        var doc = Parse(content, passphrase);
        return await BuildPreviewAsync(doc, userId, ct);
    }

    private async Task<BlueprintPreviewDto> BuildPreviewAsync(BlueprintDocument doc, Guid userId, CancellationToken ct)
    {
        var existingServers = await db.Servers
            .AsNoTracking()
            .Where(s => s.OwnerUserId == userId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var existingApps = await db.WebApps
            .AsNoTracking()
            .Where(a => a.Server.OwnerUserId == userId)
            .ToListAsync(ct);

        var servers = new List<BlueprintServerPreviewDto>();

        for (var i = 0; i < doc.Servers.Count; i++)
        {
            var server = doc.Servers[i];
            var key = server.SourceId ?? $"new-{i}";
            var host = server.Host ?? string.Empty;
            var existing = FindExistingServer(existingServers, server.SourceId,
                ServerIdentity.NormalizeHost(host), ServerIdentity.NormalizePort(server.Port));

            var apps = new List<BlueprintAppPreviewDto>();
            var taken = existing is not null
                ? existingApps.Where(a => a.ServerId == existing.Id).Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var j = 0; j < server.Apps.Count; j++)
            {
                var app = server.Apps[j];
                var appKey = $"{key}/{app.Name}/{j}";
                var existingApp = existing is not null
                    ? existingApps.FirstOrDefault(a => a.ServerId == existing.Id
                        && string.Equals(a.Name, app.Name, StringComparison.OrdinalIgnoreCase))
                    : null;

                var conflict = string.IsNullOrWhiteSpace(app.Name) || !WebAppValidators.IsValidName(app.Name)
                    ? "Invalid app name"
                    : taken.Contains(app.Name) && existingApp is null
                        ? $"An app named '{app.Name}' already exists on this server"
                        : ValidateBlueprintAppFields(app);

                apps.Add(new BlueprintAppPreviewDto(
                    appKey,
                    server.Name,
                    app.Name,
                    existingApp is null ? "New" : "Exists",
                    existingApp?.Id.ToString(),
                    conflict,
                    !string.IsNullOrWhiteSpace(app.DataArchivePath) && !string.IsNullOrWhiteSpace(app.ManifestPath)));
            }

            var serverConflict = string.IsNullOrWhiteSpace(server.Name) || string.IsNullOrWhiteSpace(server.Host)
                ? "Missing name or host"
                : null;

            servers.Add(new BlueprintServerPreviewDto(
                key,
                server.Name,
                host,
                existing is null ? "New" : "Exists",
                existing?.Id.ToString(),
                serverConflict,
                apps));
        }

        return new BlueprintPreviewDto(
            doc.SchemaVersion,
            servers,
            doc.Servers.Any(s => s.Apps.Any(a =>
                !string.IsNullOrWhiteSpace(a.DataArchivePath) && !string.IsNullOrWhiteSpace(a.ManifestPath))));
    }

    // ------------------------------------------------------------------ import
    public async Task<BlueprintImportResultDto> ImportAsync(
        string content,
        string? passphrase,
        Guid userId,
        bool isAdmin,
        bool deploy,
        IReadOnlySet<string>? selectedServerKeys,
        IReadOnlySet<string>? selectedAppKeys,
        BackupDestination? bundleDestination,
        string? bundleName,
        bool restoreAppData,
        CancellationToken ct)
    {
        if (Encoding.UTF8.GetByteCount(content) > BlueprintService.MaxDocumentBytes)
        {
            throw new InvalidOperationException("The blueprint file is too large.");
        }

        var doc = Parse(content, passphrase);

        var warnings = new List<string>();
        var createdServers = 0;
        var existingServers = 0;
        var createdApps = 0;
        var skippedApps = 0;
        var deployedApps = 0;
        var restoredApps = 0;

        var newAppsToDeploy = new List<(Server Server, WebApp App, string ComposeContent, string EnvContent)>();
        var appsToRestore = new List<(Server Server, WebApp App, string DataPath, string ManifestPath, string ComposeContent, string EnvContent, bool IsNew)>();

        using var registration = await registrationLock.AcquireAsync(userId, ct);
        var ownedServers = await db.Servers
            .Where(s => s.OwnerUserId == userId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);
        var existingApps = await db.WebApps
            .Where(a => a.Server.OwnerUserId == userId)
            .ToListAsync(ct);
        var destinations = await db.BackupDestinations
            .Where(d => d.OwnerUserId == userId)
            .ToListAsync(ct);
        var destByName = destinations.ToDictionary(d => d.Name, d => d.Id, StringComparer.OrdinalIgnoreCase);

        var importedSources = new Dictionary<string, Server>(StringComparer.OrdinalIgnoreCase);
        var scheduledRestores = new HashSet<Guid>();

        for (var i = 0; i < doc.Servers.Count; i++)
        {
            var s = doc.Servers[i];
            var key = s.SourceId ?? $"new-{i}";
            if (selectedServerKeys is not null && selectedServerKeys.Count > 0 && !selectedServerKeys.Contains(key))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(s.Name) || string.IsNullOrWhiteSpace(s.Host) || string.IsNullOrWhiteSpace(s.Username))
            {
                warnings.Add($"Skipping server '{key}': missing name, host or username.");
                continue;
            }

            Server server;
            var host = ServerIdentity.NormalizeHost(s.Host);
            var port = ServerIdentity.NormalizePort(s.Port);
            Server? existing = null;
            if (!string.IsNullOrWhiteSpace(s.SourceId))
            {
                importedSources.TryGetValue(s.SourceId, out existing);
            }
            existing ??= FindExistingServer(ownedServers, s.SourceId, host, port);

            if (existing is not null)
            {
                server = existing;
                existingServers++;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(s.PrivateKey))
                {
                    warnings.Add($"Skipping new server '{s.Name}': no SSH private key in the blueprint.");
                    continue;
                }

                if (!isAdmin)
                {
                    await hostGuard.EnsureAllowedHostAsync(host, isAdmin, ct);
                }

                (string? RepoUrl, string? Branch) source;
                try
                {
                    source = panelSource.Normalize(s.PanelRepoUrl, s.PanelBranch);
                }
                catch (ArgumentException)
                {
                    warnings.Add($"Invalid panel source for '{s.Name}'. The official source will be used.");
                    source = (null, null);
                }

                server = new Server
                {
                    Id = Guid.NewGuid(),
                    OwnerUserId = userId,
                    Name = s.Name,
                    Host = host,
                    Port = port,
                    Username = s.Username,
                    EncryptedPrivateKey = secretProtector.Protect(s.PrivateKey),
                    EncryptedPassphrase = secretProtector.ProtectOptional(s.Passphrase),
                    DockerInstalled = s.DockerInstalled,
                    CaddyEnabled = s.CaddyEnabled,
                    IsMonitoringEnabled = s.IsMonitoringEnabled,
                    OsInfo = s.OsInfo,
                    Architecture = s.Architecture,
                    SortOrder = s.SortOrder,
                    PanelDomain = s.PanelDomain,
                    PanelRepoUrl = source.RepoUrl,
                    PanelBranch = source.Branch,
                    CreatedAt = DateTime.UtcNow
                };

                server.MachineId = await hostGuard.TryReadAllowedMachineIdAsync(ssh, server, isAdmin, ct);
                var machineMatch = server.MachineId is null
                    ? null
                    : ownedServers.FirstOrDefault(x => x.MachineId == server.MachineId);
                if (machineMatch is not null)
                {
                    server = machineMatch;
                    existingServers++;
                }
                else
                {
                    db.Servers.Add(server);
                    ownedServers.Add(server);
                    createdServers++;
                }
            }

            if (!string.IsNullOrWhiteSpace(s.SourceId))
            {
                importedSources[s.SourceId] = server;
            }

            var serverAppNames = existingApps.Where(a => a.ServerId == server.Id).ToDictionary(a => a.Name, a => a, StringComparer.OrdinalIgnoreCase);

            for (var j = 0; j < s.Apps.Count; j++)
            {
                var a = s.Apps[j];
                var appKey = $"{key}/{a.Name}/{j}";
                var shortAppKey = $"{key}/{a.Name}";
                if (selectedAppKeys is not null && selectedAppKeys.Count > 0)
                {
                    var matched = selectedAppKeys.Contains(appKey) || selectedAppKeys.Contains(shortAppKey);
                    if (!matched)
                    {
                        continue;
                    }
                }

                if (string.IsNullOrWhiteSpace(a.Name) || !WebAppValidators.IsValidName(a.Name))
                {
                    warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': invalid app name.");
                    skippedApps++;
                    continue;
                }

                if (serverAppNames.TryGetValue(a.Name, out var existingApp))
                {
                    if (CanRestore(a, restoreAppData) && bundleDestination is not null && !string.IsNullOrWhiteSpace(bundleName)
                        && db.Entry(existingApp).State != EntityState.Added && scheduledRestores.Add(existingApp.Id))
                    {
                        appsToRestore.Add((server, existingApp,
                            FullBackupPackage.RemotePath(bundleDestination, bundleName, a.DataArchivePath!),
                            FullBackupPackage.RemotePath(bundleDestination, bundleName, a.ManifestPath!),
                            string.Empty, string.Empty, IsNew: false));
                    }
                    else
                    {
                        skippedApps++;
                    }

                    continue;
                }

                var isCatalog = a.SourceType == "Catalog";
                var deploymentMode = isCatalog
                    ? AppDeploymentMode.InlineCompose
                    : Enum.TryParse<AppDeploymentMode>(a.DeploymentMode, true, out var mode)
                        ? mode
                        : AppDeploymentMode.Dockerfile;

                var branch = string.IsNullOrWhiteSpace(a.Branch) ? "main" : a.Branch.Trim();
                var targetService = CustomAppCompose.NormalizeTarget(a.TargetServiceName);
                var dockerfilePath = isCatalog
                    ? string.Empty
                    : string.IsNullOrWhiteSpace(a.DockerfilePath) ? "Dockerfile" : a.DockerfilePath.Trim();
                var composeFilePath = isCatalog || deploymentMode != AppDeploymentMode.GitCompose
                    ? a.ComposeFilePath
                    : CustomAppCompose.NormalizePath(a.ComposeFilePath);

                if (!isCatalog)
                {
                    if (!WebAppValidators.IsValidBranch(branch))
                    {
                        warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': invalid branch.");
                        skippedApps++;
                        continue;
                    }

                    if (!WebAppValidators.IsValidDomain(a.Domain))
                    {
                        warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': invalid domain.");
                        skippedApps++;
                        continue;
                    }

                    if (targetService is not null && !WebAppValidators.IsValidContainerName(targetService))
                    {
                        warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': invalid target service name.");
                        skippedApps++;
                        continue;
                    }

                    if (deploymentMode == AppDeploymentMode.Dockerfile && !WebAppValidators.IsValidDockerfilePath(dockerfilePath))
                    {
                        warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': invalid Dockerfile path.");
                        skippedApps++;
                        continue;
                    }

                    if (deploymentMode == AppDeploymentMode.GitCompose)
                    {
                        var composeError = CustomAppCompose.Validate(AppDeploymentMode.GitCompose, composeFilePath!, null, targetService, null);
                        if (composeError is not null)
                        {
                            warnings.Add($"Skipping app '{a.Name}' on '{server.Name}': {composeError}");
                            skippedApps++;
                            continue;
                        }
                    }
                }

                var app = new WebApp
                {
                    Id = Guid.NewGuid(),
                    ServerId = server.Id,
                    Name = a.Name,
                    SourceType = isCatalog ? "Catalog" : "Git",
                    TemplateId = a.TemplateId,
                    DockerImage = a.DockerImage,
                    ExtraPortsJson = a.ExtraPorts.Count > 0
                        ? AppCatalogRegistry.SerializeExtraPorts(a.ExtraPorts.Select(p => new AppExtraPortDto(p.HostPort, p.InternalPort, p.Protocol)).ToList())
                        : null,
                    RepoUrl = string.IsNullOrWhiteSpace(a.RepoUrl) ? string.Empty : a.RepoUrl,
                    Branch = branch,
                    EncryptedGitToken = secretProtector.ProtectOptional(a.GitToken),
                    DockerfilePath = dockerfilePath,
                    DeploymentMode = deploymentMode,
                    ComposeFilePath = composeFilePath,
                    ComposeContent = a.ComposeContent,
                    TargetServiceName = targetService,
                    InternalPort = a.InternalPort > 0 ? a.InternalPort : 8080,
                    Domain = a.Domain,
                    HostPort = a.HostPort,
                    EncryptedEnvVars = secretProtector.ProtectOptional(string.IsNullOrWhiteSpace(a.EnvContent) ? null : a.EnvContent),
                    LastDeployStatus = "Pending",
                    CurrentCommitHash = a.CurrentCommitHash,
                    PreviousCommitHash = a.PreviousCommitHash,
                    CreatedAt = DateTime.UtcNow
                };

                db.WebApps.Add(app);
                existingApps.Add(app);
                serverAppNames.Add(a.Name, app);
                createdApps++;

                // Catalog apps are deployed entirely from their template + image + env, never
                // via `docker build` against an (empty) Dockerfile path.
                var composeContent = a.ComposeContent ?? string.Empty;
                if (app.SourceType == "Catalog")
                {
                    var generated = BuildImportedComposeContent(app, a, a.EnvContent ?? string.Empty);
                    if (generated is not null)
                    {
                        composeContent = generated;
                        app.ComposeContent = generated;
                    }
                    else
                    {
                        warnings.Add($"Catalog template '{a.TemplateId}' for '{a.Name}' is unavailable on this panel; its Compose file could not be regenerated.");
                    }
                }

                if (a.BackupPolicy is { } policy)
                {
                    var mapped = policy.DestinationNames
                        .Where(destByName.ContainsKey)
                        .Select(n => destByName[n])
                        .ToList();
                    var unmatched = policy.DestinationNames.Where(n => !destByName.ContainsKey(n)).ToList();
                    if (unmatched.Count > 0)
                    {
                        warnings.Add($"Backup policy for '{a.Name}' references unknown destination(s): {string.Join(", ", unmatched)}. Policy left disabled.");
                    }

                    db.AppBackupPolicies.Add(new AppBackupPolicy
                    {
                        AppId = app.Id,
                        Enabled = policy.Enabled && unmatched.Count == 0,
                        CronExpression = string.IsNullOrWhiteSpace(policy.CronExpression) ? "0 2 * * *" : policy.CronExpression,
                        DestinationIdsJson = JsonSerializer.Serialize(mapped, Json),
                        RetentionCount = policy.RetentionCount > 0 ? policy.RetentionCount : 7,
                        IncludeDatabaseDump = policy.IncludeDatabaseDump,
                        IncludeVolumes = policy.IncludeVolumes
                    });
                }

                if (CanRestore(a, restoreAppData) && bundleDestination is not null && !string.IsNullOrWhiteSpace(bundleName))
                {
                    appsToRestore.Add((server, app,
                        FullBackupPackage.RemotePath(bundleDestination, bundleName, a.DataArchivePath!),
                        FullBackupPackage.RemotePath(bundleDestination, bundleName, a.ManifestPath!),
                        composeContent, a.EnvContent ?? string.Empty, IsNew: true));
                }
                else if (deploy && server.DockerInstalled && !string.IsNullOrWhiteSpace(composeContent))
                {
                    newAppsToDeploy.Add((server, app, composeContent, a.EnvContent ?? string.Empty));
                }
            }
        }

        await db.SaveChangesAsync(ct);
        registration.Dispose();

        if (deploy)
        {
            foreach (var (server, app, dataPath, manifestPath, composeContent, envContent, isNew) in appsToRestore)
            {
                try
                {
                    var restoreWarnings = await restoreService.RestoreImportedAppAsync(
                        server, app, bundleDestination!, dataPath, manifestPath, composeContent, envContent, passphrase, ct);
                    warnings.AddRange(restoreWarnings);

                    app.LastDeployStatus = "Running";
                    app.LastDeployedAt = DateTime.UtcNow;
                    restoredApps++;
                    if (isNew)
                    {
                        deployedApps++;
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Restore of '{app.Name}' on '{server.Name}' failed: {ex.Message}");
                    app.LastDeployStatus = "Failed";
                }
            }

            foreach (var (server, app, composeContent, envContent) in newAppsToDeploy)
            {
                try
                {
                    await DeployImportedAppAsync(server, app, composeContent, envContent, ct);
                    app.LastDeployStatus = "Running";
                    app.LastDeployedAt = DateTime.UtcNow;
                    deployedApps++;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Deployment of '{app.Name}' on '{server.Name}' failed: {ex.Message}");
                    app.LastDeployStatus = "Failed";
                }
            }

            if (appsToRestore.Count > 0 || newAppsToDeploy.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }
        }

        return new BlueprintImportResultDto(createdServers, existingServers, createdApps, skippedApps, deployedApps, warnings, restoredApps);
    }

    private static string? ValidateBlueprintAppFields(BlueprintApp a)
    {
        if (a.SourceType == "Catalog")
        {
            return null;
        }

        var mode = Enum.TryParse<AppDeploymentMode>(a.DeploymentMode, true, out var parsed)
            ? parsed
            : AppDeploymentMode.Dockerfile;
        var branch = string.IsNullOrWhiteSpace(a.Branch) ? "main" : a.Branch.Trim();
        if (!WebAppValidators.IsValidBranch(branch))
        {
            return "Invalid branch name";
        }

        if (!WebAppValidators.IsValidDomain(a.Domain))
        {
            return "Invalid domain";
        }

        var target = CustomAppCompose.NormalizeTarget(a.TargetServiceName);
        if (target is not null && !WebAppValidators.IsValidContainerName(target))
        {
            return "Invalid target service name";
        }

        var dockerfile = string.IsNullOrWhiteSpace(a.DockerfilePath) ? "Dockerfile" : a.DockerfilePath.Trim();
        if (mode == AppDeploymentMode.Dockerfile && !WebAppValidators.IsValidDockerfilePath(dockerfile))
        {
            return "Invalid Dockerfile path";
        }

        if (mode == AppDeploymentMode.GitCompose)
        {
            var composePath = CustomAppCompose.NormalizePath(a.ComposeFilePath);
            return CustomAppCompose.Validate(AppDeploymentMode.GitCompose, composePath, null, target, null);
        }

        return null;
    }

    private static Server? FindExistingServer(
        List<Server> ownedServers, string? sourceId, string normalizedHost, int port)
    {
        var fromSource = Guid.TryParse(sourceId, out var id)
            ? ownedServers.FirstOrDefault(s => s.Id == id)
            : null;
        return fromSource ?? ownedServers.FirstOrDefault(s => ServerIdentity.MatchesAddress(s, normalizedHost, port));
    }

    private static bool CanRestore(BlueprintApp a, bool restoreAppData) =>
        restoreAppData
        && !string.IsNullOrWhiteSpace(a.DataArchivePath)
        && !string.IsNullOrWhiteSpace(a.ManifestPath)
        && FullBackupPackage.IsValidRelativePath(a.DataArchivePath)
        && FullBackupPackage.IsValidRelativePath(a.ManifestPath);

    private static string? BuildImportedComposeContent(WebApp app, BlueprintApp blueprint, string envContent)
    {
        try
        {
            var template = AppCatalogRegistry.GetById(blueprint.TemplateId);
            if (template is null)
            {
                return null;
            }

            var extraPorts = blueprint.ExtraPorts
                .Select(p => new AppExtraPortDto(p.HostPort, p.InternalPort, p.Protocol))
                .ToList();
            return AppComposeGenerator.GenerateCatalogAppCompose(app, template, extraPorts, envContent);
        }
        catch
        {
            return null;
        }
    }

    private async Task DeployImportedAppAsync(
        Server server, WebApp app, string composeContent, string envContent, CancellationToken ct)
    {
        if (composeContent.Contains("build:", StringComparison.OrdinalIgnoreCase)
            || composeContent.Contains("build ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Compose uses a build context; deploy requires the source repository.");
        }

        var appPath = AppDeploymentPaths.AppPath(app);
        var composePath = AppDeploymentPaths.ComposePath(app);
        var envPath = AppDeploymentPaths.EnvPath(app);
        var composeDir = Path.GetDirectoryName(composePath)?.Replace('\\', '/') ?? appPath;

        await ssh.RunCommandAsync(server, $"mkdir -p {ShellQuote.Single(appPath)} {ShellQuote.Single(composeDir)}", ct);
        await ssh.WriteFileAsync(server, composePath, composeContent, ct);
        await ssh.WritePrivateFileAsync(server, envPath, string.IsNullOrWhiteSpace(envContent) ? string.Empty : envContent, ct);

        var prefix = DockerCommandService.DockerPrefix(server);
        await ssh.RunCommandAsync(server, AppComposeGenerator.BuildEnsureNetworkCommand(prefix), ct);

        var upCmd = $"cd {CustomAppCompose.Quote(Path.GetDirectoryName(composePath)?.Replace('\\', '/') ?? appPath)} && " +
                    $"{prefix}docker compose -p {CustomAppCompose.Quote(app.Name)} -f {CustomAppCompose.Quote(composePath)} up -d --no-build --pull missing";
        var result = await ssh.RunCommandAsync(server, upCmd, ct);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.StdErr) ? "docker compose up failed." : result.StdErr.Trim());
        }
    }
}