using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DevOpsTools.Api.Features.Admin;
using DevOpsTools.Api.Features.Audit;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Auth;

[ApiController]
[Route("api/auth")]
public class AuthController(
    AppDbContext db,
    PasswordHasher<AppUser> passwordHasher,
    IEmailSender emailSender,
    IAuditService audit,
    IConfiguration configuration,
    SystemSettingsService systemSettings,
    InitialSetupHandler initialSetup,
    InviteHandler invites,
    GoogleTokenValidator googleTokenValidator,
    SetupTwoFactorHandler setupTwoFactor,
    ConfirmTwoFactorHandler confirmTwoFactor,
    DisableTwoFactorHandler disableTwoFactor,
    RegenerateRecoveryCodesHandler regenerateRecoveryCodes,
    LoginHandler loginHandler,
    VerifyTwoFactorLoginHandler verifyTwoFactorLogin,
    ITwoFactorChallengeTokenService challengeTokens,
    IAntiforgery antiforgery,
    ILogger<AuthController> logger) : ControllerBase
{
    private const int MinPasswordLength = 8;
    private const string DefaultTheme = "midnight";
    private static readonly HashSet<string> AllowedThemes = new(StringComparer.Ordinal)
    {
        "midnight",
        "graphite",
        "obsidian",
        "light"
    };
    private static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);
    private static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromHours(1);

    [AllowAnonymous]
    [HttpGet("csrf")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Csrf()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new { token = tokens.RequestToken });
    }

    [AllowAnonymous]
    [HttpGet("setup-status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SetupStatus(CancellationToken ct) =>
        Ok(new { needsSetup = await initialSetup.NeedsSetupAsync(ct) });

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("setup")]
    public async Task<ActionResult<AuthSessionDto>> Setup(
        [FromBody] InitialSetupRequest request,
        CancellationToken ct)
    {
        var email = NormalizeEmail(request.Email);
        if (!IsValidEmail(email))
        {
            return BadRequest(new { error = "Please enter a valid email address." });
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < MinPasswordLength)
        {
            return BadRequest(new { error = $"Password must be at least {MinPasswordLength} characters long." });
        }

        var user = await initialSetup.ExecuteAsync(
            request, email, NormalizeTheme(request.Theme), passwordHasher.HashPassword, ct);
        if (user is null)
        {
            return Conflict(new
            {
                code = "SETUP_ALREADY_COMPLETED",
                message = "Initial setup has already been completed."
            });
        }

        await SignInUserAsync(user);
        return Ok(new AuthSessionDto(user.Email, user.Role, user.AvatarUrl, user.Theme));
    }

    [AllowAnonymous]
    [HttpGet("config")]
    public async Task<ActionResult<AuthConfigDto>> Config(CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var clientId = settings.GoogleClientId;
        var enabled = settings.GoogleAuthEnabled && !string.IsNullOrWhiteSpace(clientId);
        return Ok(new AuthConfigDto(enabled, clientId));
    }

    [AllowAnonymous]
    [HttpGet("status")]
    public async Task<ActionResult<AuthStatusDto>> Status(CancellationToken ct)
    {
        var hasUsers = !await initialSetup.NeedsSetupAsync(ct);
        var settings = await GetSettingsAsync(ct);
        var registrationMode = systemSettings.GetRegistrationMode(settings);
        var registrationAllowed = hasUsers && registrationMode == RegistrationModes.Public;

        var isAuthenticated = false;
        string? email = null;
        string? theme = null;
        string? role = null;
        string? avatarUrl = null;
        var isTwoFactorEnabled = false;

        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.TryGetUserId(out var userId))
            {
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
                if (user is not null && user.IsEmailConfirmed)
                {
                    isAuthenticated = true;
                    email = user.Email;
                    theme = NormalizeTheme(user.Theme);
                    role = NormalizeRole(user.Role);
                    avatarUrl = user.AvatarUrl;
                    isTwoFactorEnabled = user.IsTwoFactorEnabled;
                }
                else
                {
                    await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }
            }
            else
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        }

        return Ok(new AuthStatusDto(
            isAuthenticated,
            email,
            registrationAllowed,
            hasUsers,
            theme,
            role,
            avatarUrl,
            registrationMode,
            isTwoFactorEnabled,
            settings.EnforceTwoFactor));
    }

    [AllowAnonymous]
    [HttpGet("invites/{token}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<InviteValidationDto>> ValidateInvite(string token, CancellationToken ct) =>
        Ok(await invites.ValidateAsync(token, ct));

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<AuthMeDto>> Me(CancellationToken ct)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !user.IsEmailConfirmed)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Unauthorized(new { error = "User not found." });
        }

        var settings = await GetSettingsAsync(ct);
        return Ok(new AuthMeDto(
            user.Id,
            user.Email,
            NormalizeRole(user.Role),
            user.AvatarUrl,
            NormalizeTheme(user.Theme),
            !string.IsNullOrEmpty(user.PasswordHash),
            !string.IsNullOrEmpty(user.GoogleSub),
            user.IsTwoFactorEnabled,
            TwoFactorRecoveryCodeStore.Count(user.RecoveryCodesHashesJson),
            settings.EnforceTwoFactor));
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        const string genericMessage = "If this email is eligible, a confirmation link has been sent. Please check your inbox.";

        if (await initialSetup.NeedsSetupAsync(ct))
        {
            return SetupRequired();
        }

        var gate = await invites.CheckRegistrationAsync(
            systemSettings.GetRegistrationMode(await GetSettingsAsync(ct)), request.InviteToken, ct);
        if (!gate.Allowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = gate.Error });
        }

        var normalizedEmail = NormalizeEmail(request.Email);
        if (!IsValidEmail(normalizedEmail))
        {
            return BadRequest(new { error = "Please enter a valid email address." });
        }

        if (string.IsNullOrEmpty(request.Password) || request.Password.Length < MinPasswordLength)
        {
            return BadRequest(new { error = $"Password must be at least {MinPasswordLength} characters long." });
        }

        var exists = await db.Users.AnyAsync(u => u.Email == normalizedEmail, ct);
        if (exists)
        {
            return Ok(new { message = genericMessage });
        }

        var adminEmails = await GetAdminEmailsAsync(ct);
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            IsEmailConfirmed = false,
            Role = IsAdminEmailIn(adminEmails, normalizedEmail) ? UserRoles.Admin : UserRoles.User,
            AuthProvider = AuthProviders.Local,
            InvitedByInviteId = gate.Invite?.Id,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        var (rawToken, authToken) = CreateToken(user.Id, AuthTokenTypes.EmailConfirmation, EmailConfirmationLifetime);

        db.Users.Add(user);
        db.AuthTokens.Add(authToken);
        if (gate.Invite is not null)
        {
            InviteHandler.Consume(gate.Invite);
        }

        if (!await TrySaveWithInviteAsync(gate.Invite is not null, ct))
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new { error = "This invite link is invalid, expired, revoked or already used." });
        }

        var confirmUrl = BuildPublicUrl("/verify-email", rawToken);
        var (subject, htmlBody) = AuthEmailTemplates.BuildEmailConfirmation(confirmUrl);

        try
        {
            await emailSender.SendAsync(user.Email, subject, htmlBody, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send confirmation email to {Email}.", user.Email);
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Account created, but failed to send verification email. Please try resending it." });
        }

        return Ok(new { message = "If this email is eligible, a confirmation link has been sent. Please check your inbox." });
    }

    /// <summary>
    /// Saves the new user together with the invite use. The invite's UsedCount is a concurrency
    /// token, so a concurrent registration on the same single-use link makes this return false.
    /// </summary>
    private async Task<bool> TrySaveWithInviteAsync(bool hasInvite, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException) when (hasInvite)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("verify-email")]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { error = "Verification token is required." });
        }

        var tokenHash = HashToken(request.Token.Trim());
        var now = DateTime.UtcNow;

        var authToken = await db.AuthTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(
                t => t.TokenHash == tokenHash && t.Type == AuthTokenTypes.EmailConfirmation,
                ct);

        if (authToken is null || authToken.UsedAt is not null || authToken.ExpiresAt <= now)
        {
            return BadRequest(new { error = "This verification link is invalid or has expired." });
        }

        authToken.UsedAt = now;
        authToken.User.IsEmailConfirmed = true;
        var adminEmails = await GetAdminEmailsAsync(ct);
        if (IsAdminEmailIn(adminEmails, authToken.User.Email))
        {
            authToken.User.Role = UserRoles.Admin;
        }

        var otherUnused = await db.AuthTokens
            .Where(t => t.UserId == authToken.UserId &&
                        t.Type == AuthTokenTypes.EmailConfirmation &&
                        t.UsedAt == null &&
                        t.Id != authToken.Id)
            .ToListAsync(ct);

        foreach (var token in otherUnused)
        {
            token.UsedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { message = "Email confirmed successfully. You can now sign in." });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("resend-verification")]
    public async Task<IActionResult> ResendVerification([FromBody] EmailOnlyRequest request, CancellationToken ct)
    {
        const string genericMessage = "If an unverified account exists for this email, a new verification link has been sent.";

        var normalizedEmail = NormalizeEmail(request.Email);
        if (!IsValidEmail(normalizedEmail))
        {
            return Ok(new { message = genericMessage });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null || user.IsEmailConfirmed)
        {
            return Ok(new { message = genericMessage });
        }

        var now = DateTime.UtcNow;
        var existingTokens = await db.AuthTokens
            .Where(t => t.UserId == user.Id && t.Type == AuthTokenTypes.EmailConfirmation && t.UsedAt == null)
            .ToListAsync(ct);

        foreach (var existing in existingTokens)
        {
            existing.UsedAt = now;
        }

        var (rawToken, authToken) = CreateToken(user.Id, AuthTokenTypes.EmailConfirmation, EmailConfirmationLifetime);
        db.AuthTokens.Add(authToken);
        await db.SaveChangesAsync(ct);

        var confirmUrl = BuildPublicUrl("/verify-email", rawToken);
        var (subject, htmlBody) = AuthEmailTemplates.BuildEmailConfirmation(confirmUrl);

        try
        {
            await emailSender.SendAsync(user.Email, subject, htmlBody, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to resend confirmation email to {Email}.", user.Email);
        }

        return Ok(new { message = genericMessage });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var adminEmails = await GetAdminEmailsAsync(ct);
        var result = await loginHandler.ExecuteAsync(
            request,
            adminEmails,
            (u, hash, pwd) => passwordHasher.VerifyHashedPassword(u, hash, pwd) switch
            {
                PasswordVerificationResult.Success => PasswordCheckOutcome.Success,
                PasswordVerificationResult.SuccessRehashNeeded => PasswordCheckOutcome.SuccessRehashNeeded,
                _ => PasswordCheckOutcome.Failed
            },
            passwordHasher.HashPassword,
            ct);

        switch (result.Outcome)
        {
            case LoginOutcome.InvalidCredentials:
                return Unauthorized(new { error = "Invalid email or password." });
            case LoginOutcome.AccountSuspended:
                return AccountSuspended();
            case LoginOutcome.EmailNotConfirmed:
                return StatusCode(
                    StatusCodes.Status403Forbidden,
                    new
                    {
                        code = "EMAIL_NOT_CONFIRMED",
                        error = "Please confirm your email address before signing in."
                    });
            case LoginOutcome.RequiresTwoFactor:
                return Ok(new TwoFactorChallengeDto(true, result.ChallengeToken!));
        }

        var user = result.User!;
        await SignInUserAsync(user);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            AuditActions.AuthLogin,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            $"Signed in with email and password ({NormalizeRole(user.Role)})",
            UserId: user.Id,
            UserEmail: user.Email));

        return Ok(new AuthSessionDto(
            user.Email,
            NormalizeRole(user.Role),
            user.AvatarUrl,
            NormalizeTheme(user.Theme)));
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("2fa/verify-login")]
    public async Task<IActionResult> VerifyTwoFactorLogin(
        [FromBody] TwoFactorVerifyLoginRequest request,
        CancellationToken ct)
    {
        var result = await verifyTwoFactorLogin.ExecuteAsync(request, ct);
        switch (result.Outcome)
        {
            case VerifyTwoFactorLoginOutcome.TooManyAttempts:
                return StatusCode(StatusCodes.Status429TooManyRequests, new
                {
                    code = result.Code,
                    error = result.Error
                });
            case VerifyTwoFactorLoginOutcome.InvalidChallenge:
            case VerifyTwoFactorLoginOutcome.InvalidCode:
                return Unauthorized(new
                {
                    code = result.Code,
                    error = result.Error,
                    attemptsRemaining = result.AttemptsRemaining
                });
            case VerifyTwoFactorLoginOutcome.AccountSuspended:
                return AccountSuspended();
        }

        var user = result.User!;
        await SignInUserAsync(user);

        return Ok(new TwoFactorLoginSessionDto(
            user.Email,
            NormalizeRole(user.Role),
            user.AvatarUrl,
            NormalizeTheme(user.Theme),
            result.RemainingRecoveryCodes,
            result.LowRecoveryCodesWarning));
    }

    [Authorize]
    [HttpPost("2fa/setup")]
    public async Task<ActionResult<TwoFactorSetupDto>> SetupTwoFactor(CancellationToken ct)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        try
        {
            return Ok(await setupTwoFactor.ExecuteAsync(userId, ct));
        }
        catch (NotFoundException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
    }

    [Authorize]
    [HttpPost("2fa/confirm")]
    public async Task<ActionResult<TwoFactorRecoveryCodesDto>> ConfirmTwoFactor(
        [FromBody] TwoFactorConfirmRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        try
        {
            return Ok(await confirmTwoFactor.ExecuteAsync(userId, request.Code, ct));
        }
        catch (BadRequestException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (NotFoundException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
    }

    [Authorize]
    [HttpPost("2fa/disable")]
    public async Task<IActionResult> DisableTwoFactor(
        [FromBody] TwoFactorDisableRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        try
        {
            await disableTwoFactor.ExecuteAsync(
                userId,
                request,
                (u, pwd) => !string.IsNullOrEmpty(u.PasswordHash)
                    && passwordHasher.VerifyHashedPassword(u, u.PasswordHash, pwd) != PasswordVerificationResult.Failed,
                ct);
            return Ok(new { message = "Two-factor authentication has been disabled." });
        }
        catch (BadRequestException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (NotFoundException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
    }

    [Authorize]
    [HttpPost("2fa/recovery-codes/regenerate")]
    public async Task<ActionResult<TwoFactorRecoveryCodesDto>> RegenerateRecoveryCodes(
        [FromBody] TwoFactorRegenerateRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        try
        {
            return Ok(await regenerateRecoveryCodes.ExecuteAsync(userId, request.Code, ct));
        }
        catch (BadRequestException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (NotFoundException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("google")]
    public async Task<IActionResult> GoogleLogin(
        [FromBody] GoogleLoginRequest request,
        CancellationToken ct)
    {
        if (await initialSetup.NeedsSetupAsync(ct))
        {
            return SetupRequired();
        }

        var authSettings = await GetSettingsAsync(ct);
        var googleClientId = authSettings.GoogleClientId;
        var adminEmails = AdminEmailConfig.ParseList(authSettings.AdminEmails);
        if (string.IsNullOrWhiteSpace(googleClientId))
        {
            return BadRequest(new { error = "Google Sign-In is not configured on this server." });
        }

        var rawToken = (request.IdToken ?? request.Credential ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(rawToken))
        {
            return BadRequest(new { error = "Google credential token is required." });
        }

        GoogleIdentity payload;
        try
        {
            payload = await googleTokenValidator.ValidateAsync(rawToken, googleClientId, ct);
        }
        catch (InvalidGoogleTokenException ex)
        {
            logger.LogWarning(ex, "Rejected invalid or expired Google ID token.");
            return Unauthorized(new { error = "Invalid or expired Google credential." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to validate Google ID token.");
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Could not verify Google token right now. Please try again." });
        }

        if (!payload.EmailVerified)
        {
            return Unauthorized(new { error = "Google account email address is not verified." });
        }

        var googleSub = string.IsNullOrWhiteSpace(payload.Subject) ? string.Empty : payload.Subject.Trim();
        var normalizedEmail = NormalizeEmail(payload.Email);
        if (string.IsNullOrEmpty(googleSub) || !IsValidEmail(normalizedEmail))
        {
            return BadRequest(new { error = "Google token is missing a valid subject or email address." });
        }

        var pictureUrl = string.IsNullOrWhiteSpace(payload.Picture) ? null : payload.Picture.Trim();
        if (pictureUrl is { Length: > 1000 })
        {
            pictureUrl = null;
        }

        var displayName = string.IsNullOrWhiteSpace(payload.Name) ? null : payload.Name.Trim();
        if (displayName is { Length: > 200 })
        {
            displayName = displayName[..200];
        }

        string auditAction;
        string auditDetails;

        // 1. Look up by immutable Google Subject ("sub")
        var user = await db.Users.FirstOrDefaultAsync(u => u.GoogleSub == googleSub, ct);
        if (user is not null)
        {
            if (!user.IsActive)
            {
                return AccountSuspended();
            }

            var updated = false;
            if (string.IsNullOrWhiteSpace(user.DisplayName) && !string.IsNullOrWhiteSpace(displayName))
            {
                user.DisplayName = displayName;
                updated = true;
            }

            if (!user.IsEmailConfirmed)
            {
                user.IsEmailConfirmed = true;
                updated = true;
            }

            if (string.IsNullOrWhiteSpace(user.AvatarUrl) && !string.IsNullOrWhiteSpace(pictureUrl))
            {
                user.AvatarUrl = pictureUrl;
                updated = true;
            }

            if (IsAdminEmailIn(adminEmails, user.Email) && !string.Equals(user.Role, UserRoles.Admin, StringComparison.Ordinal))
            {
                user.Role = UserRoles.Admin;
                updated = true;
            }

            if (updated)
            {
                await db.SaveChangesAsync(ct);
            }

            auditAction = AuditActions.AuthGoogleLogin;
            auditDetails = $"Signed in with Google ({NormalizeRole(user.Role)})";
        }
        else
        {
            // 2. Look up existing user by normalized Email for automatic Account Linking
            user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
            if (user is not null)
            {
                if (!user.IsActive)
                {
                    return AccountSuspended();
                }

                if (string.IsNullOrWhiteSpace(user.DisplayName) && !string.IsNullOrWhiteSpace(displayName))
                {
                    user.DisplayName = displayName;
                }

                if (!string.IsNullOrWhiteSpace(user.GoogleSub)
                    && !string.Equals(user.GoogleSub, googleSub, StringComparison.Ordinal))
                {
                    return Unauthorized(new { error = "This email is already linked to a different Google account." });
                }

                // Prevent pre-account takeover if someone pre-registered an unconfirmed account with a password.
                // Confirmed accounts preserve their existing PasswordHash for hybrid password + Google login.
                if (!user.IsEmailConfirmed)
                {
                    user.PasswordHash = null;
                    user.IsEmailConfirmed = true;

                    var now = DateTime.UtcNow;
                    var unusedTokens = await db.AuthTokens
                        .Where(t => t.UserId == user.Id && t.UsedAt == null)
                        .ToListAsync(ct);
                    foreach (var t in unusedTokens)
                    {
                        t.UsedAt = now;
                    }
                }

                user.GoogleSub = googleSub;
                if (string.IsNullOrWhiteSpace(user.AvatarUrl) && !string.IsNullOrWhiteSpace(pictureUrl))
                {
                    user.AvatarUrl = pictureUrl;
                }

                if (IsAdminEmailIn(adminEmails, normalizedEmail))
                {
                    user.Role = UserRoles.Admin;
                }

                await db.SaveChangesAsync(ct);

                auditAction = AuditActions.AuthGoogleLink;
                auditDetails = $"Linked Google account to existing user ({NormalizeRole(user.Role)})";
            }
            else
            {
                // 3. Provision a new Google-authenticated user
                var gate = await invites.CheckRegistrationAsync(
                    systemSettings.GetRegistrationMode(authSettings), request.InviteToken, ct);
                if (!gate.Allowed)
                {
                    return StatusCode(StatusCodes.Status403Forbidden, new { error = gate.Error });
                }

                var assignedRole = IsAdminEmailIn(adminEmails, normalizedEmail) ? UserRoles.Admin : UserRoles.User;
                user = new AppUser
                {
                    Id = Guid.NewGuid(),
                    Email = normalizedEmail,
                    PasswordHash = null,
                    IsEmailConfirmed = true,
                    Role = assignedRole,
                    GoogleSub = googleSub,
                    DisplayName = displayName,
                    AuthProvider = AuthProviders.Google,
                    InvitedByInviteId = gate.Invite?.Id,
                    AvatarUrl = pictureUrl,
                    Theme = DefaultTheme,
                    CreatedAt = DateTime.UtcNow
                };

                db.Users.Add(user);
                if (gate.Invite is not null)
                {
                    InviteHandler.Consume(gate.Invite);
                }

                if (!await TrySaveWithInviteAsync(gate.Invite is not null, ct))
                {
                    return StatusCode(StatusCodes.Status403Forbidden,
                        new { error = "This invite link is invalid, expired, revoked or already used." });
                }

                auditAction = AuditActions.AuthGoogleRegister;
                auditDetails = $"Created account via Google Sign-In ({assignedRole})";
            }
        }

        if (user.IsTwoFactorEnabled)
        {
            return Ok(new TwoFactorChallengeDto(true, challengeTokens.CreateChallengeToken(user.Id)));
        }

        await SignInUserAsync(user);

        await audit.LogAsync(new AuditEvent(
            AuditCategories.Auth,
            auditAction,
            AuditTargetTypes.User,
            user.Id.ToString(),
            user.Email,
            auditDetails,
            UserId: user.Id,
            UserEmail: user.Email));

        return Ok(new AuthSessionDto(
            user.Email,
            NormalizeRole(user.Role),
            user.AvatarUrl,
            NormalizeTheme(user.Theme)));
    }

    [Authorize]
    [HttpPut("preferences")]
    public async Task<ActionResult<UserPreferencesDto>> UpdatePreferences(
        [FromBody] UpdatePreferencesRequest request,
        CancellationToken ct)
    {
        var normalizedTheme = (request.Theme ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedThemes.Contains(normalizedTheme))
        {
            return BadRequest(new
            {
                error = $"Invalid theme '{request.Theme}'. Allowed themes: {string.Join(", ", AllowedThemes)}."
            });
        }

        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(new { error = "Invalid session." });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return Unauthorized(new { error = "User not found." });
        }

        user.Theme = normalizedTheme;
        await db.SaveChangesAsync(ct);

        return Ok(new UserPreferencesDto(user.Theme));
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new { message = "Signed out." });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword([FromBody] EmailOnlyRequest request, CancellationToken ct)
    {
        const string genericMessage = "If an account exists for this email, a password reset link has been sent.";

        var normalizedEmail = NormalizeEmail(request.Email);
        if (!IsValidEmail(normalizedEmail))
        {
            return Ok(new { message = genericMessage });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null)
        {
            return Ok(new { message = genericMessage });
        }

        var now = DateTime.UtcNow;
        var existingTokens = await db.AuthTokens
            .Where(t => t.UserId == user.Id && t.Type == AuthTokenTypes.PasswordReset && t.UsedAt == null)
            .ToListAsync(ct);

        foreach (var existing in existingTokens)
        {
            existing.UsedAt = now;
        }

        var (rawToken, authToken) = CreateToken(user.Id, AuthTokenTypes.PasswordReset, PasswordResetLifetime);
        db.AuthTokens.Add(authToken);
        await db.SaveChangesAsync(ct);

        var resetUrl = BuildPublicUrl("/reset-password", rawToken);
        var (subject, htmlBody) = AuthEmailTemplates.BuildPasswordReset(resetUrl);

        try
        {
            await emailSender.SendAsync(user.Email, subject, htmlBody, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to send password reset email to {Email}.", user.Email);
        }

        return Ok(new { message = genericMessage });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return BadRequest(new { error = "Reset token is required." });
        }

        if (string.IsNullOrEmpty(request.NewPassword) || request.NewPassword.Length < MinPasswordLength)
        {
            return BadRequest(new { error = $"Password must be at least {MinPasswordLength} characters long." });
        }

        var tokenHash = HashToken(request.Token.Trim());
        var now = DateTime.UtcNow;

        var authToken = await db.AuthTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(
                t => t.TokenHash == tokenHash && t.Type == AuthTokenTypes.PasswordReset,
                ct);

        if (authToken is null || authToken.UsedAt is not null || authToken.ExpiresAt <= now)
        {
            return BadRequest(new { error = "This password reset link is invalid or has expired." });
        }

        authToken.UsedAt = now;
        authToken.User.PasswordHash = passwordHasher.HashPassword(authToken.User, request.NewPassword);
        authToken.User.IsEmailConfirmed = true;

        var otherUnused = await db.AuthTokens
            .Where(t => t.UserId == authToken.UserId &&
                        t.Type == AuthTokenTypes.PasswordReset &&
                        t.UsedAt == null &&
                        t.Id != authToken.Id)
            .ToListAsync(ct);

        foreach (var token in otherUnused)
        {
            token.UsedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { message = "Your password has been reset. You can now sign in." });
    }

    private ObjectResult AccountSuspended() =>
        StatusCode(StatusCodes.Status403Forbidden, new
        {
            code = "ACCOUNT_SUSPENDED",
            error = "This account has been suspended. Contact an administrator."
        });

    private async Task SignInUserAsync(AppUser user)
    {
        user.LastLoginAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var role = NormalizeRole(user.Role);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.Email),
            new(ClaimTypes.Role, role),
            new("role", role)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = true,
            IssuedUtc = DateTimeOffset.UtcNow
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            authProperties);

        HttpContext.User = principal;
    }

    private SystemSettingsSnapshot? _settingsCache;

    private async Task<SystemSettingsSnapshot> GetSettingsAsync(CancellationToken ct) =>
        _settingsCache ??= await systemSettings.GetSnapshotAsync(ct);

    private async Task<HashSet<string>> GetAdminEmailsAsync(CancellationToken ct) =>
        AdminEmailConfig.ParseList((await GetSettingsAsync(ct)).AdminEmails);

    private static bool IsAdminEmailIn(HashSet<string> adminEmails, string? email) =>
        !string.IsNullOrWhiteSpace(email) && adminEmails.Contains(email.Trim().ToLowerInvariant());

    private ObjectResult SetupRequired() =>
        StatusCode(StatusCodes.Status403Forbidden, new
        {
            code = "SETUP_REQUIRED",
            error = "Complete initial setup at /api/auth/setup before registering."
        });

    private static string NormalizeRole(string? role) =>
        string.Equals(role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase)
            ? UserRoles.Admin
            : UserRoles.User;

    private static string NormalizeTheme(string? theme) =>
        theme is not null && AllowedThemes.Contains(theme) ? theme : DefaultTheme;

    private string BuildPublicUrl(string path, string rawToken)
    {
        var baseUrl = (configuration["App:PublicBaseUrl"] ?? "http://localhost:5173").TrimEnd('/');
        return $"{baseUrl}{path}?token={Uri.EscapeDataString(rawToken)}";
    }

    private static (string RawToken, AuthToken Entity) CreateToken(Guid userId, string type, TimeSpan lifetime)
    {
        var rawBytes = RandomNumberGenerator.GetBytes(32);
        var rawToken = WebEncoders.Base64UrlEncode(rawBytes);
        var tokenHash = HashToken(rawToken);

        var entity = new AuthToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = tokenHash,
            Type = type,
            ExpiresAt = DateTime.UtcNow.Add(lifetime)
        };

        return (rawToken, entity);
    }

    private static string HashToken(string rawToken)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hashBytes);
    }

    private static string NormalizeEmail(string? email) =>
        (email ?? string.Empty).Trim().ToLowerInvariant();

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 255)
        {
            return false;
        }

        try
        {
            var addr = new MailAddress(email);
            return string.Equals(addr.Address, email, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
