using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sindri.Tests;

public sealed class UserAdminTests
{
    [Fact]
    public async Task AdminCannotDemoteSuspendOrDeleteSelfButCanManageOthers()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var admin = panel.CreateClient();
        await TestPanel.SetupAsync(admin);

        using var anon = panel.CreateClient();
        using var reg = await anon.PostAsJsonAsync("/api/auth/register",
            new { email = "member@example.test", password = "test-password-123" });
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);

        var users = await admin.GetFromJsonAsync<JsonElement>("/api/admin/users");
        Assert.Equal(2, users.GetArrayLength());
        var me = users.EnumerateArray().Single(u => u.GetProperty("email").GetString() == "admin@example.test");
        var other = users.EnumerateArray().Single(u => u.GetProperty("email").GetString() == "member@example.test");
        Assert.False(me.TryGetProperty("passwordHash", out _));
        var myId = me.GetProperty("id").GetGuid();
        var otherId = other.GetProperty("id").GetGuid();

        using var demote = await admin.PatchAsJsonAsync($"/api/admin/users/{myId}", new { role = "User" });
        Assert.Equal(HttpStatusCode.Forbidden, demote.StatusCode);
        using var suspendSelf = await admin.PatchAsJsonAsync($"/api/admin/users/{myId}", new { isActive = false });
        Assert.Equal(HttpStatusCode.Forbidden, suspendSelf.StatusCode);
        using var deleteSelf = await admin.DeleteAsync($"/api/admin/users/{myId}");
        Assert.Equal(HttpStatusCode.Forbidden, deleteSelf.StatusCode);

        using var promote = await admin.PatchAsJsonAsync($"/api/admin/users/{otherId}", new { role = "Admin", isActive = false });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
        var updated = await promote.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Admin", updated.GetProperty("role").GetString());
        Assert.False(updated.GetProperty("isActive").GetBoolean());

        var admins = await admin.GetFromJsonAsync<JsonElement>("/api/admin/users?role=Admin&search=member");
        Assert.Equal(1, admins.GetArrayLength());

        using var anonList = await anon.GetAsync("/api/admin/users");
        Assert.Equal(HttpStatusCode.Unauthorized, anonList.StatusCode);

        using var del = await admin.DeleteAsync($"/api/admin/users/{otherId}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);
    }
}
