using System.Text.Json;
using DevOpsTools.Api.Features.Audit;
using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Backups;

[Authorize]
[ApiController]
[Route("api/backups/blueprint")]
public class BlueprintController(
    AppDbContext db,
    BlueprintService blueprint,
    BackupStorageService storage,
    IAuditService audit) : ControllerBase
{
    private Guid CurrentUserId => User.GetRequiredUserId();

    [HttpPost("export")]
    public async Task<IActionResult> Export(
        [FromBody] ExportBlueprintRequestDto request, CancellationToken ct)
    {
        var userId = CurrentUserId;
        if (BlueprintCrypto.ValidatePassphrase(request.Passphrase) is { } passphraseError)
        {
            return BadRequest(new { error = passphraseError });
        }

        var passphrase = request.Passphrase!.Trim();
        var doc = await blueprint.BuildDocumentAsync(userId, User.IsAdmin(), ct);

        if (request.DestinationId is { } destinationId)
        {
            var destination = await db.BackupDestinations
                .FirstOrDefaultAsync(d => d.Id == destinationId && d.OwnerUserId == userId, ct);
            if (destination is null)
            {
                return NotFound(new { error = "Destination not found." });
            }

            var content = BlueprintService.EncryptDocument(doc, passphrase);
            var rel = $"blueprints/sindri-blueprint-{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}.json";
            await storage.UploadTextAsync(destination, rel, content, ct);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.BlueprintExported,
                AuditTargetTypes.Blueprint,
                TargetName: "sindri-blueprint.json",
                Details: $"Servers={doc.Servers.Count}; Destination={destination.Name}; Encrypted=yes",
                UserId: userId));

            return Ok(new BlueprintExportResultDto(
                true, destination.Name, rel, doc.Servers.Count, doc.Servers.Sum(s => s.Apps.Count), []));
        }

        var downloadContent = BlueprintService.EncryptDocument(doc, passphrase);
        var bytes = System.Text.Encoding.UTF8.GetBytes(downloadContent);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BlueprintExported,
            AuditTargetTypes.Blueprint,
            TargetName: "sindri-blueprint.json",
            Details: $"Servers={doc.Servers.Count}; Download; Encrypted=yes",
            UserId: userId));

        Response.Headers.CacheControl = "no-store";
        return File(bytes, "application/json", "sindri-blueprint.json");
    }

    [HttpPost("preview")]
    [RequestSizeLimit(BlueprintService.MaxDocumentBytes + 1024)]
    public async Task<ActionResult<BlueprintPreviewDto>> Preview(CancellationToken ct)
    {
        var userId = CurrentUserId;
        BlueprintSource source;
        try
        {
            source = await ReadSourceAsync(userId, ct);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        try
        {
            return Ok(await blueprint.PreviewAsync(source.Content, source.Passphrase, userId, ct));
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("import")]
    [RequestSizeLimit(BlueprintService.MaxDocumentBytes + 1024)]
    public async Task<ActionResult<BlueprintImportResultDto>> Import(CancellationToken ct)
    {
        var userId = CurrentUserId;
        BlueprintSource source;
        try
        {
            source = await ReadSourceAsync(userId, ct);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        var form = Request.Form;
        var deploy = bool.TryParse(form["deploy"].ToString(), out var d) && d;
        var restoreAppData = bool.TryParse(form["restoreAppData"].ToString(), out var r) && r;

        if (restoreAppData && (source.BundleDestination is null || source.BundleName is null || !deploy))
        {
            return BadRequest(new { error = "Restoring app data requires a destination bundle and deployment." });
        }

        IReadOnlySet<string>? serverKeys = ParseKeys(form["selectedServerKeys"].ToString());
        IReadOnlySet<string>? appKeys = ParseKeys(form["selectedAppKeys"].ToString());

        try
        {
            var result = await blueprint.ImportAsync(
                content: source.Content,
                passphrase: source.Passphrase,
                userId: userId,
                isAdmin: User.IsAdmin(),
                deploy: deploy,
                selectedServerKeys: serverKeys,
                selectedAppKeys: appKeys,
                bundleDestination: source.BundleDestination,
                bundleName: source.BundleName,
                restoreAppData: restoreAppData,
                ct: ct);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.BlueprintImported,
                AuditTargetTypes.Blueprint,
                TargetName: source.BundleName ?? "sindri-blueprint.json",
                Details: $"CreatedServers={result.CreatedServers}; ExistingServers={result.ExistingServers}; CreatedApps={result.CreatedApps}; SkippedApps={result.SkippedApps}; Deployed={result.DeployedApps}; Restored={result.RestoredApps}",
                UserId: userId));

            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    private sealed record BlueprintSource(
        string Content,
        string? Passphrase,
        BackupDestination? BundleDestination,
        string? BundleName);

    private async Task<BlueprintSource> ReadSourceAsync(Guid userId, CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        var file = form.Files.FirstOrDefault();

        var hasBundleSelector = !string.IsNullOrWhiteSpace(form["destinationId"].ToString())
            || !string.IsNullOrWhiteSpace(form["bundleName"].ToString());

        if (file is not null && hasBundleSelector)
        {
            throw new InvalidOperationException("Provide either an uploaded file or a destination bundle, not both.");
        }

        if (file is not null)
        {
            if (file.Length > BlueprintService.MaxDocumentBytes)
            {
                throw new InvalidOperationException("The blueprint file is too large.");
            }

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            var content = System.Text.Encoding.UTF8.GetString(ms.ToArray());
            var passphrase = form["passphrase"].ToString();
            return new BlueprintSource(content, string.IsNullOrWhiteSpace(passphrase) ? null : passphrase, null, null);
        }

        if (!Guid.TryParse(form["destinationId"].ToString(), out var destinationId))
        {
            throw new InvalidOperationException("Select a destination to load the bundle from.");
        }

        var bundleName = form["bundleName"].ToString();
        if (!FullBackupPackage.IsValidBundleName(bundleName))
        {
            throw new InvalidOperationException("Invalid bundle name.");
        }

        var destination = await db.BackupDestinations
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == destinationId && d.OwnerUserId == userId, ct)
            ?? throw new InvalidOperationException("Destination not found.");

        var remotePath = FullBackupPackage.RemotePath(destination, bundleName, FullBackupPackage.BlueprintFileName);
        var size = await storage.SizeAsync(destination, remotePath, ct);
        if (size > BlueprintService.MaxDocumentBytes)
        {
            throw new InvalidOperationException("The remote blueprint is too large.");
        }

        var bundleContent = await storage.DownloadTextAsync(destination, remotePath, ct);
        var passphrase2 = form["passphrase"].ToString();
        return new BlueprintSource(
            bundleContent,
            string.IsNullOrWhiteSpace(passphrase2) ? null : passphrase2,
            destination,
            bundleName);
    }

    private static IReadOnlySet<string>? ParseKeys(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(raw);
            return list?.ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>();
        }
        catch
        {
            return null;
        }
    }
}