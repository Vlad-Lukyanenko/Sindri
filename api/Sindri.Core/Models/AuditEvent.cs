using Sindri.Core.Enums;

namespace Sindri.Core.Models;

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
    string Status = AuditStatuses.Success,
    Guid? UserId = null,
    string? UserEmail = null);