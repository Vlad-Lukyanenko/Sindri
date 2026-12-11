namespace Sindri.Core.Entities;

/// <summary>Single- or multi-use registration invitation identified by an opaque URL-safe token.</summary>
public class InviteLink
{
    public Guid Id { get; set; }

    /// <summary>Cryptographically strong base64url token (at least 32 random bytes).</summary>
    public string Token { get; set; } = string.Empty;

    public string? Note { get; set; }

    /// <summary>1 = single use, null = unlimited.</summary>
    public int? MaxUses { get; set; }

    public int UsedCount { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid CreatedByUserId { get; set; }

    public bool IsValid(DateTimeOffset now) => GetStatus(now) == InviteStatuses.Active;

    public string GetStatus(DateTimeOffset now)
    {
        if (RevokedAt is not null) return InviteStatuses.Revoked;
        if (MaxUses is not null && UsedCount >= MaxUses) return InviteStatuses.Used;
        if (ExpiresAt is not null && ExpiresAt <= now) return InviteStatuses.Expired;
        return InviteStatuses.Active;
    }
}

public static class InviteStatuses
{
    public const string Active = "Active";
    public const string Used = "Used";
    public const string Expired = "Expired";
    public const string Revoked = "Revoked";
}
