using Sindri.Core.Models;

namespace Sindri.Core.Abstractions;

public interface IAuditService
{
    /// <summary>
    /// Persists a single audit event using an independent DbContext scope.
    /// Never throws back into the caller: any failure is captured as a warning
    /// so the primary operation is never broken by audit logging.
    /// </summary>
    Task LogAsync(AuditEvent auditEvent);
}