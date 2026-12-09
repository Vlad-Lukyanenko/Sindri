using System.Security.Claims;
using DevOpsTools.Api.Data;
using Microsoft.Extensions.DependencyInjection;

namespace DevOpsTools.Api.Features.Audit;

/// <summary>
/// A single audit-worthy action, intentionally free of any secret material.
/// The service derives user, email and client IP from the ambient HTTP request.
/// </summary>
public sealed record AuditEvent(
    string Category,
    string Action,
    string TargetType,
    string? TargetId = null,
    string? TargetName = null,
    string? Details = null,
    string Status = AuditStatuses.Success);

public interface IAuditService
{
    /// <summary>
    /// Persists a single audit event using an independent DbContext scope.
    /// Never throws back into the caller: any failure is captured as a warning
    /// so the primary operation is never broken by audit logging.
    /// </summary>
    Task LogAsync(AuditEvent auditEvent);
}

public sealed class AuditService(
    IServiceScopeFactory scopeFactory,
    IHttpContextAccessor httpContextAccessor,
    ILogger<AuditService> logger) : IAuditService
{
    public async Task LogAsync(AuditEvent auditEvent)
    {
        try
        {
            var httpContext = httpContextAccessor.HttpContext;
            var principal = httpContext?.User;

            var userIdClaim = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            Guid? userId = Guid.TryParse(userIdClaim, out var parsed) ? parsed : null;

            var email = principal?.FindFirstValue(ClaimTypes.Email)
                ?? principal?.Identity?.Name;

            var ipAddress = httpContext?.Connection.RemoteIpAddress?.ToString();

            var entry = new AuditLog
            {
                Id = Guid.NewGuid(),
                CreatedAt = DateTime.UtcNow,
                UserId = userId,
                UserEmail = string.IsNullOrWhiteSpace(email) ? null : email,
                Category = auditEvent.Category,
                Action = auditEvent.Action,
                TargetType = auditEvent.TargetType,
                TargetId = auditEvent.TargetId,
                TargetName = auditEvent.TargetName,
                Details = Trim(auditEvent.Details, 2000),
                IpAddress = ipAddress,
                Status = auditEvent.Status
            };

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AuditLogs.Add(entry);
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to write audit event {Action} ({Category}) for {TargetName}",
                auditEvent.Action,
                auditEvent.Category,
                auditEvent.TargetName);
        }
    }

    private static string? Trim(string? value, int maxLength) =>
        value is { Length: > 0 } && value.Length > maxLength
            ? $"{value[..(maxLength - 1)]}…"
            : value;
}
