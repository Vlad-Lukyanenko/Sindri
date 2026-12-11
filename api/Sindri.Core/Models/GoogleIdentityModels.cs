namespace Sindri.Core.Models;

public sealed record GoogleIdentity(
    string Subject,
    string? Email,
    bool EmailVerified,
    string? Picture,
    string? Name = null);