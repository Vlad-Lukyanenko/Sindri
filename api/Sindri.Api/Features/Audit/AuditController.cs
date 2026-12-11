using DevOpsTools.Api.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Audit;

public sealed record AuditLogDto(
    Guid Id,
    DateTime CreatedAt,
    Guid? UserId,
    string? UserEmail,
    string Category,
    string Action,
    string TargetType,
    string? TargetId,
    string? TargetName,
    string? Details,
    string? IpAddress,
    string Status);

public sealed record AuditLogPageDto(
    IReadOnlyList<AuditLogDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);

[Authorize]
[ApiController]
[Route("api/audit")]
public class AuditController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AuditLogPageDto>> List(
        [FromQuery] string? category,
        [FromQuery] string? status,
        [FromQuery] string? search,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        IQueryable<AuditLog> query = db.AuditLogs
            .AsNoTracking()
            .Where(a => a.OwnerUserId == userId);

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(a => a.Category == category.Trim());
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(a => a.Status == status.Trim());
        }

        if (from is not null)
        {
            query = query.Where(a => a.CreatedAt >= from.Value.ToUniversalTime());
        }

        if (to is not null)
        {
            query = query.Where(a => a.CreatedAt <= to.Value.ToUniversalTime());
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            // lower()-based contains is provider-neutral (PostgreSQL + InMemory) and
            // folds actions, emails, IPs and resource names; the parameter is
            // normalized the same way.
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(a =>
                (a.UserEmail != null && a.UserEmail.ToLower().Contains(term)) ||
                a.Action.ToLower().Contains(term) ||
                (a.TargetName != null && a.TargetName.ToLower().Contains(term)) ||
                (a.TargetId != null && a.TargetId.ToLower().Contains(term)) ||
                (a.IpAddress != null && a.IpAddress.ToLower().Contains(term)) ||
                (a.Details != null && a.Details.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogDto(
                a.Id,
                a.CreatedAt,
                a.UserId,
                a.UserEmail,
                a.Category,
                a.Action,
                a.TargetType,
                a.TargetId,
                a.TargetName,
                a.Details,
                a.IpAddress,
                a.Status))
            .ToListAsync(ct);

        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));

        return Ok(new AuditLogPageDto(items, totalCount, page, pageSize, totalPages));
    }
}
