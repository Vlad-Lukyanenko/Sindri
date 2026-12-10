using System.ComponentModel.DataAnnotations;

namespace Sindri.Application.Features.Servers;

public record SwapAuditItemDto(
    string Status,
    string Details,
    bool CanAutoFix,
    long SwapTotalBytes,
    long DiskAvailableBytes,
    string? BlockedReason = null);

public record SshPasswordAuthAuditItemDto(
    string Status,
    string Details,
    bool CanAutoFix,
    bool HasAuthorizedKeys,
    bool UsesSshKey,
    string? BlockedReason = null);

public record UfwAuditItemDto(
    string Status,
    string Details,
    bool CanAutoFix,
    bool Installed,
    int SshPort,
    List<string> Rules);

public record Fail2banAuditItemDto(
    string Status,
    string Details,
    bool CanAutoFix);

public record ServerHardeningAuditDto(
    SwapAuditItemDto Swap,
    SshPasswordAuthAuditItemDto SshPasswordAuth,
    UfwAuditItemDto Ufw,
    Fail2banAuditItemDto Fail2ban,
    int WarningsCount,
    DateTimeOffset CheckedAt);

public record CreateSwapRequest(
    [Range(1, 16)] int SizeGb = 2);

public record HardeningActionResultDto(
    bool Success,
    string Message,
    string Output,
    ServerHardeningAuditDto Audit);
