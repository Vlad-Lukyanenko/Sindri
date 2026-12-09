using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DevOpsTools.Api.Data;
using DevOpsTools.Api.Infrastructure.Email;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Features.Auth;

[ApiController]
[Route("api/auth")]
public class AuthController(
    AppDbContext db,
    PasswordHasher<AppUser> passwordHasher,
    IEmailSender emailSender,
    IConfiguration configuration,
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
    [HttpGet("status")]
    public async Task<ActionResult<AuthStatusDto>> Status(CancellationToken ct)
    {
        var hasUsers = await db.Users.AnyAsync(ct);
        var registrationAllowed = IsRegistrationAllowed();

        var isAuthenticated = false;
        string? email = null;
        string? theme = null;

        if (User.Identity?.IsAuthenticated == true)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(userIdClaim, out var userId))
            {
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
                if (user is not null && user.IsEmailConfirmed)
                {
                    isAuthenticated = true;
                    email = user.Email;
                    theme = AllowedThemes.Contains(user.Theme) ? user.Theme : DefaultTheme;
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

        return Ok(new AuthStatusDto(isAuthenticated, email, registrationAllowed, hasUsers, theme));
    }

    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        if (!IsRegistrationAllowed())
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Registration is disabled." });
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
            return Conflict(new { error = "An account with this email already exists." });
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            IsEmailConfirmed = false,
            CreatedAt = DateTime.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        var (rawToken, authToken) = CreateToken(user.Id, AuthTokenTypes.EmailConfirmation, EmailConfirmationLifetime);

        db.Users.Add(user);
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
            logger.LogError(ex, "Failed to send confirmation email to {Email}.", user.Email);
            return StatusCode(
                StatusCodes.Status502BadGateway,
                new { error = "Account created, but failed to send verification email. Please try resending it." });
        }

        return Ok(new { message = "Account created. Please check your email to confirm your address." });
    }

    [AllowAnonymous]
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
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var normalizedEmail = NormalizeEmail(request.Email);
        if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrEmpty(request.Password))
        {
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);
        if (user is null)
        {
            return Unauthorized(new { error = "Invalid email or password." });
        }

        var verifyResult = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verifyResult == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new { error = "Invalid email or password." });
        }

        if (verifyResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await db.SaveChangesAsync(ct);
        }

        if (!user.IsEmailConfirmed)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new
                {
                    code = "EMAIL_NOT_CONFIRMED",
                    error = "Please confirm your email address before signing in."
                });
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Name, user.Email)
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

        return Ok(new
        {
            email = user.Email,
            theme = AllowedThemes.Contains(user.Theme) ? user.Theme : DefaultTheme
        });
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

        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdClaim, out var userId))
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

    private bool IsRegistrationAllowed() =>
        configuration.GetValue("Auth:AllowRegistration", true);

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
