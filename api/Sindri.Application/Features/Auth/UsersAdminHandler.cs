using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Auth;

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string? DisplayName,
    string Role,
    string AuthProvider,
    bool IsActive,
    string? InviteNote,
    bool InvitedByLink,
    DateTime CreatedAt,
    DateTimeOffset? LastLoginAt,
    int ServersCount,
    int AppsCount);

public sealed record UpdateUserRequest(string? Role = null, bool? IsActive = null);

public enum UserAdminStatus { Ok, NotFound, Invalid, Forbidden }

public sealed record UserAdminResult(UserAdminStatus Status, string? Error = null, AdminUserDto? User = null);

/// <summary>Admin-only user listing, role/active changes and deletion.</summary>
public sealed class UsersAdminHandler(AppDbContext db, SystemSettingsService settings)
{
    public async Task<List<AdminUserDto>> ListAsync(string? search, string? role, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(u => u.Email.ToLower().Contains(term)
                                     || (u.DisplayName != null && u.DisplayName.ToLower().Contains(term)));
        }

        if (string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
            query = query.Where(u => u.Role == UserRoles.Admin);
        else if (string.Equals(role, UserRoles.User, StringComparison.OrdinalIgnoreCase))
            query = query.Where(u => u.Role != UserRoles.Admin);

        var users = await query.OrderBy(u => u.CreatedAt).ToListAsync(ct);
        var ids = users.Select(u => u.Id).ToList();

        var servers = await db.Servers.AsNoTracking()
            .Where(s => ids.Contains(s.OwnerUserId))
            .Select(s => new { s.Id, s.OwnerUserId })
            .ToListAsync(ct);
        var webApps = await db.WebApps.AsNoTracking().Select(a => a.ServerId).ToListAsync(ct);
        var services = await db.DeployedServices.AsNoTracking().Select(a => a.ServerId).ToListAsync(ct);
        var appsPerServer = webApps.Concat(services).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());

        var inviteIds = users.Where(u => u.InvitedByInviteId != null).Select(u => u.InvitedByInviteId!.Value).Distinct().ToList();
        var notes = await db.InviteLinks.AsNoTracking()
            .Where(i => inviteIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Note, ct);

        return users.Select(u =>
        {
            var owned = servers.Where(s => s.OwnerUserId == u.Id).ToList();
            var apps = owned.Sum(s => appsPerServer.GetValueOrDefault(s.Id));
            var invited = u.InvitedByInviteId is { } iid;
            return new AdminUserDto(
                u.Id, u.Email, u.DisplayName, u.Role == UserRoles.Admin ? UserRoles.Admin : UserRoles.User,
                u.AuthProvider, u.IsActive,
                invited ? notes.GetValueOrDefault(u.InvitedByInviteId!.Value) : null, invited,
                u.CreatedAt, u.LastLoginAt, owned.Count, apps);
        }).ToList();
    }

    public async Task<UserAdminResult> UpdateAsync(Guid id, UpdateUserRequest request, Guid currentUserId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return new(UserAdminStatus.NotFound, "User not found.");

        var newRole = request.Role?.Trim();
        if (newRole is not null && newRole != UserRoles.Admin && newRole != UserRoles.User)
            return new(UserAdminStatus.Invalid, "Role must be 'User' or 'Admin'.");

        var roleChange = newRole is not null && newRole != user.Role;
        var activeChange = request.IsActive is { } a && a != user.IsActive;

        if (id == currentUserId && (roleChange || request.IsActive == false))
            return new(UserAdminStatus.Forbidden, "You cannot change the role of or suspend your own account.");

        if (roleChange && newRole == UserRoles.User)
        {
            var snapshot = await settings.GetSnapshotAsync(ct);
            var protectedEmails = (snapshot.AdminEmails ?? string.Empty)
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(e => e.ToLowerInvariant());
            if (protectedEmails.Contains(user.Email.Trim().ToLowerInvariant()))
                return new(UserAdminStatus.Forbidden, "This address is listed in Administrator emails and always keeps the Admin role.");
        }

        if (roleChange) user.Role = newRole!;
        if (activeChange) user.IsActive = request.IsActive!.Value;
        await db.SaveChangesAsync(ct);

        return new(UserAdminStatus.Ok, User: (await ListAsync(user.Email, null, ct)).First(x => x.Id == id));
    }

    public async Task<UserAdminResult> DeleteAsync(Guid id, Guid currentUserId, CancellationToken ct)
    {
        if (id == currentUserId) return new(UserAdminStatus.Forbidden, "You cannot delete your own account.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return new(UserAdminStatus.NotFound, "User not found.");
        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
        return new(UserAdminStatus.Ok);
    }
}
