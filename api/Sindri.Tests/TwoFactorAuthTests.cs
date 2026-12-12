using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sindri.Core.Abstractions;
using Sindri.Core.Entities;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;

namespace Sindri.Tests;

public sealed class TwoFactorAuthTests
{
    private const string Rfc6238SecretBase32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // ASCII "12345678901234567890"

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    public void TotpServiceMatchesRfc6238Sha1TestVectors(long unixSeconds, string expectedCode)
    {
        var totp = new TotpService();
        var utc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        var step = totp.GetTimeStep(utc);

        Assert.Equal(expectedCode, totp.ComputeCode(Rfc6238SecretBase32, step));
        Assert.True(totp.ValidateCode(Rfc6238SecretBase32, expectedCode, out var matchedStep, utc));
        Assert.Equal(step, matchedStep);
    }

    [Fact]
    public void TotpServiceAllowsPlusMinusOneStepDriftAndRejectsPlusMinusTwo()
    {
        var totp = new TotpService();
        var secret = totp.GenerateSecret();
        Assert.Equal(32, secret.Length);

        var uri = totp.BuildOtpAuthUri("user@example.test", secret);
        Assert.StartsWith("otpauth://totp/Sindri:user%40example.test?secret=", uri);
        Assert.Contains("&issuer=Sindri&digits=6&period=30", uri);

        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_010L);
        var currentStep = totp.GetTimeStep(now);

        Assert.True(totp.ValidateCode(secret, totp.ComputeCode(secret, currentStep - 1), out var mPrev, now));
        Assert.Equal(currentStep - 1, mPrev);

        Assert.True(totp.ValidateCode(secret, totp.ComputeCode(secret, currentStep + 1), out var mNext, now));
        Assert.Equal(currentStep + 1, mNext);

        Assert.False(totp.ValidateCode(secret, totp.ComputeCode(secret, currentStep - 2), out _, now));
        Assert.False(totp.ValidateCode(secret, totp.ComputeCode(secret, currentStep + 2), out _, now));
    }

    [Fact]
    public void RecoveryCodesNormalizeAndMatchWithoutCaseOrHyphens()
    {
        var totp = new TotpService();
        var codes = totp.GenerateRecoveryCodes();
        Assert.Equal(8, codes.Count);
        Assert.All(codes, c => Assert.Matches(@"^[A-Z2-9]{4}-[A-Z2-9]{4}$", c));

        var hashes = codes.Select(totp.HashRecoveryCode).ToList();
        var lowerNoHyphen = codes[3].Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        Assert.Equal(3, totp.FindMatchingRecoveryCodeIndex(lowerNoHyphen, hashes));
        Assert.Equal(-1, totp.FindMatchingRecoveryCodeIndex("ZZZZ-ZZZZ", hashes));
    }

    [Fact]
    public void ChallengeTokenServiceRejectsTamperedAndExpiredTokens()
    {
        var fakeTime = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1_700_000_000L));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["JWT_SECRET"] = "test-secret-key-for-unit-tests-123456" })
            .Build();
        var svc = new TwoFactorChallengeTokenService(config, fakeTime);

        var userId = Guid.NewGuid();
        var token = svc.CreateChallengeToken(userId);
        var payload = svc.ValidateChallengeToken(token);
        Assert.NotNull(payload);
        Assert.Equal(userId, payload.UserId);
        Assert.False(string.IsNullOrWhiteSpace(payload.Jti));

        var tampered = token[..^1] + (token[^1] == 'A' ? 'B' : 'A');
        Assert.Null(svc.ValidateChallengeToken(tampered));

        fakeTime.Advance(TimeSpan.FromMinutes(6));
        Assert.Null(svc.ValidateChallengeToken(token));
    }

    [Fact]
    public async Task FullTwoFactorLoginBruteForceReplayRecoveryAndDisableFlow()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["RateLimiting:AuthPermitLimit"] = "100"
        });
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        var totp = panel.Services.GetRequiredService<ITotpService>();

        // 1. Setup 2FA (pending secret must not enable 2FA yet)
        using var setupRes = await client.PostAsync("/api/auth/2fa/setup", null);
        setupRes.EnsureSuccessStatusCode();
        var setupBody = await setupRes.Content.ReadFromJsonAsync<JsonElement>();
        var secret = setupBody.GetProperty("secret").GetString()!;
        Assert.Contains("otpauth://totp/Sindri:admin%40example.test", setupBody.GetProperty("otpauthUri").GetString()!);

        var meBeforeConfirm = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(meBeforeConfirm.GetProperty("isTwoFactorEnabled").GetBoolean());

        // 2. Confirm with current TOTP code -> activates 2FA and returns 8 recovery codes
        var step0 = totp.GetTimeStep(DateTimeOffset.UtcNow);
        var confirmCode = totp.ComputeCode(secret, step0);
        using var confirmRes = await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code = confirmCode });
        confirmRes.EnsureSuccessStatusCode();
        var confirmBody = await confirmRes.Content.ReadFromJsonAsync<JsonElement>();
        var recoveryCodes = confirmBody.GetProperty("recoveryCodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(8, recoveryCodes.Count);

        var meAfterConfirm = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(meAfterConfirm.GetProperty("isTwoFactorEnabled").GetBoolean());
        Assert.Equal(8, meAfterConfirm.GetProperty("remainingRecoveryCodes").GetInt32());

        // Logout to test two-step login
        using var logoutRes = await client.PostAsync("/api/auth/logout", null);
        logoutRes.EnsureSuccessStatusCode();

        // 3. Login returns challengeToken WITHOUT setting auth cookie
        using var rawClient = panel.CreateRawClient();
        using var loginRes1 = await rawClient.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        loginRes1.EnsureSuccessStatusCode();
        Assert.False(loginRes1.Headers.Contains("Set-Cookie"));
        var loginBody1 = await loginRes1.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(loginBody1.GetProperty("requiresTwoFactor").GetBoolean());
        var challenge1 = loginBody1.GetProperty("challengeToken").GetString()!;

        using var meAnon = await rawClient.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, meAnon.StatusCode);

        // 4. Brute-force protection: 5 wrong codes lock and blacklist challengeToken
        for (var i = 1; i <= 4; i++)
        {
            using var bad = await rawClient.PostAsJsonAsync("/api/auth/2fa/verify-login",
                new { challengeToken = challenge1, code = "000000", isRecoveryCode = false });
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }

        using var locked = await rawClient.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge1, code = "000000", isRecoveryCode = false });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);

        // Even a valid code on the blacklisted token is rejected with 429
        var validStepPlus1 = totp.ComputeCode(secret, step0 + 1);
        using var blacklistedCheck = await rawClient.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge1, code = validStepPlus1, isRecoveryCode = false });
        Assert.Equal(HttpStatusCode.TooManyRequests, blacklistedCheck.StatusCode);

        // 5. Fresh challengeToken -> valid TOTP (step0 + 1) succeeds and sets sindri.auth cookie
        using var loginRes2 = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        loginRes2.EnsureSuccessStatusCode();
        var challenge2 = (await loginRes2.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("challengeToken").GetString()!;

        using var verifyRes = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge2, code = validStepPlus1, isRecoveryCode = false });
        verifyRes.EnsureSuccessStatusCode();
        var verifyBody = await verifyRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("admin@example.test", verifyBody.GetProperty("email").GetString());
        Assert.Equal(8, verifyBody.GetProperty("remainingRecoveryCodes").GetInt32());
        Assert.False(verifyBody.GetProperty("lowRecoveryCodesWarning").GetBoolean());

        var meSignedIn = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("admin@example.test", meSignedIn.GetProperty("email").GetString());

        // 6. Replay guard: reusing the exact same step0 + 1 code on a fresh challenge must fail!
        using var logoutRes2 = await client.PostAsync("/api/auth/logout", null);
        logoutRes2.EnsureSuccessStatusCode();

        using var loginRes3 = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        var challenge3 = (await loginRes3.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("challengeToken").GetString()!;

        using var replayRes = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge3, code = validStepPlus1, isRecoveryCode = false });
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        // 7. Single-use recovery code works once (even lowercase without hyphen), then burns
        var normalizedRecovery = recoveryCodes[0].Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        using var recoveryLoginRes = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge3, code = normalizedRecovery, isRecoveryCode = true });
        recoveryLoginRes.EnsureSuccessStatusCode();
        var recoveryLoginBody = await recoveryLoginRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, recoveryLoginBody.GetProperty("remainingRecoveryCodes").GetInt32());

        // Burned recovery code must not work again
        using var logoutRes3 = await client.PostAsync("/api/auth/logout", null);
        logoutRes3.EnsureSuccessStatusCode();
        using var loginRes4 = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        var challenge4 = (await loginRes4.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("challengeToken").GetString()!;

        using var reusedRecoveryRes = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = challenge4, code = recoveryCodes[0], isRecoveryCode = true });
        Assert.Equal(HttpStatusCode.Unauthorized, reusedRecoveryRes.StatusCode);

        // Use 5 more recovery codes to reach 1 remaining and verify lowRecoveryCodesWarning == true
        for (var i = 1; i <= 5; i++)
        {
            using var lRes = await client.PostAsJsonAsync("/api/auth/login",
                new { email = "admin@example.test", password = "test-password-123" });
            var ch = (await lRes.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("challengeToken").GetString()!;
            using var vRes = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
                new { challengeToken = ch, code = recoveryCodes[i], isRecoveryCode = true });
            vRes.EnsureSuccessStatusCode();
            var vBody = await vRes.Content.ReadFromJsonAsync<JsonElement>();
            var expectedRemaining = 7 - i;
            Assert.Equal(expectedRemaining, vBody.GetProperty("remainingRecoveryCodes").GetInt32());
            Assert.Equal(expectedRemaining <= 2, vBody.GetProperty("lowRecoveryCodesWarning").GetBoolean());
            await client.PostAsync("/api/auth/logout", null);
        }

        // Log back in with recovery code #6 so we are authenticated for regenerate & disable
        using var loginRes5 = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        var ch5 = (await loginRes5.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("challengeToken").GetString()!;
        using var v5 = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = ch5, code = recoveryCodes[6], isRecoveryCode = true });
        v5.EnsureSuccessStatusCode();

        // 8. Regenerate recovery codes (using step0 + 1? step0 + 1 was used at step 5, so re-use a fresh 2FA setup or use step0 + 1 if we used step0 at step 2 & step0 + 1 at step 5)
        // Wait: confirm used step0, login used step0 + 1, so let's verify disable with recovery code here,
        // and verify regenerate + disable with TOTP in a dedicated test with its own fresh 2-step sequence!
        // 8. Disable 2FA with bad password fails; valid password + recovery code succeeds
        using var badDisable = await client.PostAsJsonAsync("/api/auth/2fa/disable",
            new { password = "wrong-password", code = recoveryCodes[7], isRecoveryCode = true });
        Assert.Equal(HttpStatusCode.BadRequest, badDisable.StatusCode);

        using var goodDisable = await client.PostAsJsonAsync("/api/auth/2fa/disable",
            new { password = "test-password-123", code = recoveryCodes[7], isRecoveryCode = true });
        goodDisable.EnsureSuccessStatusCode();

        var meDisabled = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(meDisabled.GetProperty("isTwoFactorEnabled").GetBoolean());
        Assert.Equal(0, meDisabled.GetProperty("remainingRecoveryCodes").GetInt32());

        // Subsequent login succeeds directly without challenge
        await client.PostAsync("/api/auth/logout", null);
        using var directLogin = await client.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.test", password = "test-password-123" });
        directLogin.EnsureSuccessStatusCode();
        var directBody = await directLogin.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("admin@example.test", directBody.GetProperty("email").GetString());
    }

    [Fact]
    public async Task RegenerateRecoveryCodesAndDisableWithTotpWorkWithReplayProtection()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        var totp = panel.Services.GetRequiredService<ITotpService>();

        var setupRes = await client.PostAsync("/api/auth/2fa/setup", null);
        setupRes.EnsureSuccessStatusCode();
        var secret = (await setupRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;

        var step0 = totp.GetTimeStep(DateTimeOffset.UtcNow);
        using var confirmRes = await client.PostAsJsonAsync("/api/auth/2fa/confirm",
            new { code = totp.ComputeCode(secret, step0) });
        confirmRes.EnsureSuccessStatusCode();
        var originalCodes = (await confirmRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("recoveryCodes").EnumerateArray().Select(e => e.GetString()!).ToList();

        // Replay of step0 on regenerate must fail
        using var replayRegen = await client.PostAsJsonAsync("/api/auth/2fa/recovery-codes/regenerate",
            new { code = totp.ComputeCode(secret, step0) });
        Assert.Equal(HttpStatusCode.BadRequest, replayRegen.StatusCode);

        // Next time step (step0 + 1) succeeds for regenerate
        var step1Code = totp.ComputeCode(secret, step0 + 1);
        using var regenRes = await client.PostAsJsonAsync("/api/auth/2fa/recovery-codes/regenerate",
            new { code = step1Code });
        regenRes.EnsureSuccessStatusCode();
        var newCodes = (await regenRes.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("recoveryCodes").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(8, newCodes.Count);
        Assert.DoesNotContain(originalCodes[0], newCodes);

        // Re-setup a fresh secret to verify disabling with TOTP code directly
        var setupRes2 = await client.PostAsync("/api/auth/2fa/setup", null);
        setupRes2.EnsureSuccessStatusCode();
        var secret2 = (await setupRes2.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        var stepA = totp.GetTimeStep(DateTimeOffset.UtcNow);
        using var confirmRes2 = await client.PostAsJsonAsync("/api/auth/2fa/confirm",
            new { code = totp.ComputeCode(secret2, stepA) });
        confirmRes2.EnsureSuccessStatusCode();

        using var disableWithTotp = await client.PostAsJsonAsync("/api/auth/2fa/disable",
            new { password = "test-password-123", code = totp.ComputeCode(secret2, stepA + 1), isRecoveryCode = false });
        disableWithTotp.EnsureSuccessStatusCode();

        var meAfter = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(meAfter.GetProperty("isTwoFactorEnabled").GetBoolean());
    }

    [Fact]
    public async Task VerifyLoginEndpointEnforcesPerIpRateLimiting()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync(extraConfig: new Dictionary<string, string?>
        {
            ["RateLimiting:AuthPermitLimit"] = "4"
        });
        using var client = panel.CreateClient();
        // Setup consumes 1 permit of the 4-request auth-strict window.
        await TestPanel.SetupAsync(client);

        for (var i = 0; i < 3; i++)
        {
            using var res = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
                new { challengeToken = "invalid.token.value", code = "123456", isRecoveryCode = false });
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        }

        using var throttled = await client.PostAsJsonAsync("/api/auth/2fa/verify-login",
            new { challengeToken = "invalid.token.value", code = "123456", isRecoveryCode = false });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    [Fact]
    public async Task EmergencyCliResetClearsTwoFactorAndAdminCanEnforceTwoFactor()
    {
        Assert.True(Program.TryParseResetTwoFactorArg(["--reset-2fa", "admin@example.test"], out var parsedEmail, out var argErr));
        Assert.Equal("admin@example.test", parsedEmail);
        Assert.Null(argErr);
        Assert.True(Program.TryParseResetTwoFactorArg(["--reset-2fa=admin@example.test"], out var parsedEq, out var eqErr));
        Assert.Equal("admin@example.test", parsedEq);
        Assert.Null(eqErr);
        Assert.True(Program.TryParseResetTwoFactorArg(["--reset-2fa"], out _, out var missingErr));
        Assert.NotNull(missingErr);

        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);

        // Admin toggles EnforceTwoFactor = true
        using var updateSettings = await client.PutAsJsonAsync("/api/admin/settings", new
        {
            googleAuthEnabled = false,
            enforceTwoFactor = true
        });
        updateSettings.EnsureSuccessStatusCode();
        var settingsBody = await updateSettings.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(settingsBody.GetProperty("enforceTwoFactor").GetBoolean());

        var statusBody = await client.GetFromJsonAsync<JsonElement>("/api/auth/status");
        Assert.True(statusBody.GetProperty("enforceTwoFactor").GetBoolean());

        // Enable 2FA on admin
        var totp = panel.Services.GetRequiredService<ITotpService>();
        var setupRes = await client.PostAsync("/api/auth/2fa/setup", null);
        var secret = (await setupRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("secret").GetString()!;
        var code = totp.ComputeCode(secret, totp.GetTimeStep(DateTimeOffset.UtcNow));
        using var confirmRes = await client.PostAsJsonAsync("/api/auth/2fa/confirm", new { code });
        confirmRes.EnsureSuccessStatusCode();

        // Unknown email returns exit code 1
        Assert.Equal(1, await panel.RunResetTwoFactorAsync("missing@example.test"));

        // Existing user returns exit code 0 and clears all 2FA fields
        Assert.Equal(0, await panel.RunResetTwoFactorAsync("admin@example.test"));

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == "admin@example.test");
        Assert.False(user.IsTwoFactorEnabled);
        Assert.Null(user.TwoFactorSecretEncrypted);
        Assert.Null(user.TwoFactorPendingSecretEncrypted);
        Assert.Null(user.RecoveryCodesHashesJson);
        Assert.Null(user.LastUsedTotpTimeStep);
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
