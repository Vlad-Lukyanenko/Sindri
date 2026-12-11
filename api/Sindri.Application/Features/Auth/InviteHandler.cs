using System.Security.Cryptography;

using Microsoft.EntityFrameworkCore;

namespace Sindri.Application.Features.Auth;

public sealed record InviteLinkDto(
    Guid Id,
    string Token,
    string? Note,
    int? MaxUses,
    int UsedCount,
    string Status,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    DateTimeOffset CreatedAt);

public sealed record CreateInviteRequest(string? Note = null, int? MaxUses = null, int? ExpiresInHours = null);

public sealed record InviteValidationDto(bool Valid, string? Reason = null);

/// <summary>Result of the registration gate: either an invite to consume (may be null) or an error.</summary>
public sealed record RegistrationGate(InviteLink? Invite, string? Error)
{
    public bool Allowed => Error is null;
}

public sealed class InviteHandler(AppDbContext db)
{
    public async Task<List<InviteLinkDto>> ListAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var items = await db.InviteLinks.AsNoTracking().ToListAsync(ct);
        return items.OrderByDescending(i => i.CreatedAt).Select(i => ToDto(i, now)).ToList();
    }

    public async Task<InviteLinkDto> CreateAsync(CreateInviteRequest request, Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > 200 }) note = note[..200];

        var invite = new InviteLink
        {
            Id = Guid.NewGuid(),
            Token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd((char)61).Replace((char)43, (char)45).Replace((char)47, (char)95),
            Note = note,
            MaxUses = request.MaxUses,
            UsedCount = 0,
            ExpiresAt = request.ExpiresInHours is { } h ? now.AddHours(h) : null,
            CreatedAt = now,
            CreatedByUserId = userId
        };

        db.InviteLinks.Add(invite);
        await db.SaveChangesAsync(ct);
        return ToDto(invite, now);
    }

    public async Task<bool> RevokeAsync(Guid id, CancellationToken ct)
    {
        var invite = await db.InviteLinks.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invite is null) return false;
        invite.RevokedAt ??= DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<InviteValidationDto> ValidateAsync(string? token, CancellationToken ct)
    {
        var invite = await FindAsync(token, track: false, ct);
        if (invite is null) return new InviteValidationDto(false, "This invite link is not valid.");
        return invite.GetStatus(DateTimeOffset.UtcNow) switch
        {
            InviteStatuses.Active => new InviteValidationDto(true),
            InviteStatuses.Used => new InviteValidationDto(false, "This invite link has already been used."),
            InviteStatuses.Expired => new InviteValidationDto(false, "This invite link has expired."),
            _ => new InviteValidationDto(false, "This invite link has been revoked.")
        };
    }

    /// <summary>
    /// Applies the registration mode to a new-account attempt. On success returns the tracked
    /// invite (if any) — the caller must call <see cref="Consume"/> and save it in the same
    /// SaveChanges as the new user so the use is only counted when the user is created.
    /// </summary>
    public async Task<RegistrationGate> CheckRegistrationAsync(string mode, string? token, CancellationToken ct)
    {
        if (mode == RegistrationModes.Disabled)
            return new RegistrationGate(null, "Registration is disabled.");

        var invite = string.IsNullOrWhiteSpace(token) ? null : await FindAsync(token, track: true, ct);
        var valid = invite is not null && invite.IsValid(DateTimeOffset.UtcNow);

        if (mode == RegistrationModes.InviteOnly && !valid)
            return new RegistrationGate(null, string.IsNullOrWhiteSpace(token)
                ? "Registration is by invitation only. Please use a valid invite link."
                : "This invite link is invalid, expired, revoked or already used.");

        return new RegistrationGate(valid ? invite : null, null);
    }

    public static void Consume(InviteLink invite) => invite.UsedCount++;

    private Task<InviteLink?> FindAsync(string? token, bool track, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) return Task.FromResult<InviteLink?>(null);
        var t = token.Trim();
        var query = track ? db.InviteLinks : db.InviteLinks.AsNoTracking();
        return query.FirstOrDefaultAsync(i => i.Token == t, ct);
    }

    private static InviteLinkDto ToDto(InviteLink i, DateTimeOffset now) =>
        new(i.Id, i.Token, i.Note, i.MaxUses, i.UsedCount, i.GetStatus(now), i.ExpiresAt, i.RevokedAt, i.CreatedAt);
}
