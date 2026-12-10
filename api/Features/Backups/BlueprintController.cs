using System.Text.Json;
using DevOpsTools.Api.Data;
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
        var doc = await blueprint.BuildDocumentAsync(userId, User.IsAdmin(), ct);

        if (request.DestinationId is { } destinationId)
        {
            var destination = await db.BackupDestinations
                .FirstOrDefaultAsync(d => d.Id == destinationId && d.OwnerUserId == userId, ct);
            if (destination is null)
            {
                return NotFound(new { error = "Destination not found." });
            }

            var content = BlueprintService.EncryptDocument(doc, request.Passphrase);
            var rel = $"blueprints/sindri-blueprint-{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}.json";
            await storage.UploadTextAsync(destination, rel, content, ct);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.BlueprintExported,
                AuditTargetTypes.Blueprint,
                TargetName: "sindri-blueprint.json",
                Details: $"Servers={doc.Servers.Count}; Destination={destination.Name}; Encrypted={(string.IsNullOrWhiteSpace(request.Passphrase) ? "no" : "yes")}",
                UserId: userId));

            return Ok(new BlueprintExportResultDto(
                true, destination.Name, rel, doc.Servers.Count, doc.Servers.Sum(s => s.Apps.Count), []));
        }

        var downloadContent = BlueprintService.EncryptDocument(doc, request.Passphrase);
        var bytes = System.Text.Encoding.UTF8.GetBytes(downloadContent);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Config,
            AuditActions.BlueprintExported,
            AuditTargetTypes.Blueprint,
            TargetName: "sindri-blueprint.json",
            Details: $"Servers={doc.Servers.Count}; Download; Encrypted={(string.IsNullOrWhiteSpace(request.Passphrase) ? "no" : "yes")}",
            UserId: userId));

        Response.Headers.CacheControl = "no-store";
        return File(bytes, "application/json", "sindri-blueprint.json");
    }

    [HttpPost("preview")]
    [RequestSizeLimit(BlueprintService.MaxDocumentBytes + 1024)]
    public async Task<ActionResult<BlueprintPreviewDto>> Preview(CancellationToken ct)
    {
        var userId = CurrentUserId;
        var (content, passphrase, error) = await ReadUploadAsync(ct);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        try
        {
            return Ok(await blueprint.PreviewAsync(content, passphrase, userId, ct));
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
        var (content, passphrase, error) = await ReadUploadAsync(ct);
        if (error is not null)
        {
            return BadRequest(new { error });
        }

        var form = Request.Form;
        var deploy = bool.TryParse(form["deploy"].ToString(), out var d) && d;

        IReadOnlySet<string>? serverKeys = ParseKeys(form["selectedServerKeys"].ToString());
        IReadOnlySet<string>? appKeys = ParseKeys(form["selectedAppKeys"].ToString());

        try
        {
            var result = await blueprint.ImportAsync(
                content, passphrase, userId, User.IsAdmin(), deploy, serverKeys, appKeys, ct);

            await audit.LogAsync(new AuditEvent(
                AuditCategories.Config,
                AuditActions.BlueprintImported,
                AuditTargetTypes.Blueprint,
                TargetName: "sindri-blueprint.json",
                Details: $"CreatedServers={result.CreatedServers}; ExistingServers={result.ExistingServers}; CreatedApps={result.CreatedApps}; SkippedApps={result.SkippedApps}; Deployed={result.DeployedApps}",
                UserId: userId));

            return Ok(result);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    private async Task<(string Content, string? Passphrase, string? Error)> ReadUploadAsync(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        var file = form.Files.FirstOrDefault()
            ?? throw new InvalidOperationException("Attach the blueprint file.");

        if (file.Length > BlueprintService.MaxDocumentBytes)
        {
            return (string.Empty, null, "The blueprint file is too large.");
        }

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        var content = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        var passphrase = form["passphrase"].ToString();
        return (content, string.IsNullOrWhiteSpace(passphrase) ? null : passphrase, null);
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