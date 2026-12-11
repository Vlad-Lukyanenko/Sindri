using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sindri.Tests;

public sealed class InviteLinkTests
{
    [Fact]
    public async Task SingleUseInviteRegistersOneUserAndRejectsReuse()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var admin = panel.CreateClient();
        await TestPanel.SetupAsync(admin);

        using var mode = await admin.PutAsJsonAsync("/api/admin/settings",
            new { googleAuthEnabled = false, registrationMode = "InviteOnly" });
        mode.EnsureSuccessStatusCode();

        using var created = await admin.PostAsJsonAsync("/api/admin/invites",
            new { note = "friend", maxUses = 1, expiresInHours = 24 });
        created.EnsureSuccessStatusCode();
        var invite = await created.Content.ReadFromJsonAsync<JsonElement>();
        var token = invite.GetProperty("token").GetString()!;
        Assert.True(token.Length >= 43);

        using var anon = panel.CreateClient();
        var check = await anon.GetFromJsonAsync<JsonElement>($"/api/auth/invites/{token}");
        Assert.True(check.GetProperty("valid").GetBoolean());

        using var noToken = await anon.PostAsJsonAsync("/api/auth/register",
            new { email = "a@example.test", password = "test-password-123" });
        Assert.Equal(HttpStatusCode.Forbidden, noToken.StatusCode);

        using var first = await anon.PostAsJsonAsync("/api/auth/register",
            new { email = "a@example.test", password = "test-password-123", inviteToken = token });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await anon.PostAsJsonAsync("/api/auth/register",
            new { email = "b@example.test", password = "test-password-123", inviteToken = token });
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);

        check = await anon.GetFromJsonAsync<JsonElement>($"/api/auth/invites/{token}");
        Assert.False(check.GetProperty("valid").GetBoolean());

        var list = await admin.GetFromJsonAsync<JsonElement>("/api/admin/invites");
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal("Used", item.GetProperty("status").GetString());
        Assert.Equal(1, item.GetProperty("usedCount").GetInt32());

        using var revoke = await admin.DeleteAsync($"/api/admin/invites/{item.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
    }

    [Fact]
    public async Task DisabledModeRejectsRegistrationAndInvitesRequireAdmin()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var admin = panel.CreateClient();
        await TestPanel.SetupAsync(admin);
        using var mode = await admin.PutAsJsonAsync("/api/admin/settings",
            new { googleAuthEnabled = false, registrationMode = "Disabled" });
        mode.EnsureSuccessStatusCode();

        using var anon = panel.CreateClient();
        using var register = await anon.PostAsJsonAsync("/api/auth/register",
            new { email = "a@example.test", password = "test-password-123" });
        Assert.Equal(HttpStatusCode.Forbidden, register.StatusCode);
        using var list = await anon.GetAsync("/api/admin/invites");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }
}
