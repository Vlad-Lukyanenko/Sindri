using Sindri.Application.Features.Audit;

namespace Sindri.Application.Features.Auth;

public sealed class InitialSetupHandler(InitialSetupStore store, IAuditService audit)
{
    private static readonly SemaphoreSlim SetupLock = new(1, 1);

    public Task<bool> NeedsSetupAsync(CancellationToken ct) => store.NeedsSetupAsync(ct);

    public async Task<AppUser?> ExecuteAsync(
        InitialSetupRequest request,
        string normalizedEmail,
        string theme,
        Func<AppUser, string, string> hashPassword,
        CancellationToken ct)
    {
        AppUser? administrator;
        await SetupLock.WaitAsync(ct);
        try
        {
            administrator = await store.TryCreateAsync(() =>
            {
                var user = new AppUser
                {
                    Email = normalizedEmail,
                    IsEmailConfirmed = true,
                    Role = UserRoles.Admin,
                    Theme = theme
                };
                user.PasswordHash = hashPassword(user, request.Password);
                return user;
            }, request.AllowRegistration, request.GoogleClientId, ct);
        }
        finally
        {
            SetupLock.Release();
        }

        if (administrator is not null)
        {
            await audit.LogAsync(new AuditEvent(
                AuditCategories.Auth,
                AuditActions.AuthInitialSetup,
                AuditTargetTypes.User,
                administrator.Id.ToString(),
                administrator.Email,
                "Initial administrator account created",
                UserId: administrator.Id,
                UserEmail: administrator.Email));
        }

        return administrator;
    }
}
