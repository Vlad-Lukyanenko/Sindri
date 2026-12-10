using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sindri.Application.Features.Servers;
using Sindri.Core.Entities;
using Sindri.Core.Enums;
using Sindri.Infrastructure.Persistence;
using DevOpsTools.Api.Hubs;

namespace Sindri.Tests;

public sealed class StartupTests
{
    [Fact]
    public async Task ColdStartAppliesMigrationsAndResolvesTransportAndWorkers()
    {
        await using var panel = new TestPanel();
        Assert.False(Directory.Exists(panel.DataPath));
        await panel.StartAsync(replaceExternalServices: false);
        using var client = panel.CreateClient();
        using var health = await client.GetAsync("/health");
        health.EnsureSuccessStatusCode();
        Assert.True(File.Exists(Path.Combine(panel.DataPath, "sindri.db")));
        Assert.Equal(48, Convert.FromBase64String(await File.ReadAllTextAsync(
            Path.Combine(panel.DataPath, ".jwt_secret"))).Length);

        await using var scope = panel.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.NotEmpty(applied);
        Assert.Equal(db.Database.GetMigrations().ToArray(), applied);
        Assert.False(await db.Users.AnyAsync());

        var actions = services.GetRequiredService<IActionDescriptorCollectionProvider>();
        var controllers = actions.ActionDescriptors.Items.OfType<ControllerActionDescriptor>()
            .Select(action => action.ControllerTypeInfo.AsType()).Distinct().ToArray();
        Assert.NotEmpty(controllers);
        foreach (var controller in controllers)
        {
            Assert.IsType(controller, services.GetRequiredService(controller));
        }
        Assert.NotNull(services.GetRequiredService<TerminalHub>());
        Assert.NotNull(services.GetRequiredService<SshShellHub>());

        var registeredWorkers = panel.Services.GetServices<IHostedService>().Select(s => s.GetType()).ToHashSet();
        var application = typeof(PanelSourceSettings).Assembly;
        foreach (var worker in application.GetTypes().Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(BackgroundService))))
        {
            Assert.Contains(worker, registeredWorkers);
        }
        Assert.All(typeof(AppUser).Assembly.GetReferencedAssemblies(),
            reference => Assert.StartsWith("System.", reference.Name!));
        Assert.DoesNotContain(application.GetReferencedAssemblies(),
            reference => reference.Name!.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConcurrentSetupCreatesOneAdminAndIssuesWorkingHttpCookie()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var first = panel.CreateClient();
        using var second = panel.CreateClient();

        var initialStatus = await first.GetFromJsonAsync<JsonElement>("/api/auth/setup-status");
        Assert.True(initialStatus.GetProperty("needsSetup").GetBoolean());
        using var earlyRegistration = await first.PostAsJsonAsync("/api/auth/register", TestPanel.Credentials());
        Assert.Equal(HttpStatusCode.Forbidden, earlyRegistration.StatusCode);

        var attempts = await Task.WhenAll(
            first.PostAsJsonAsync("/api/auth/setup", TestPanel.Credentials()),
            second.PostAsJsonAsync("/api/auth/setup", TestPanel.Credentials("second@example.test")));
        using var winner = Assert.Single(attempts, response => response.IsSuccessStatusCode);
        using var conflict = Assert.Single(attempts, response => !response.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, winner.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("SETUP_ALREADY_COMPLETED", (await conflict.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("code").GetString());
        var cookie = Assert.Single(winner.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("sindri.auth=", cookie);
        Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase);
        var signedIn = ReferenceEquals(winner, attempts[0]) ? first : second;
        var me = await signedIn.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(UserRoles.Admin, me.GetProperty("role").GetString());
        var status = await signedIn.GetFromJsonAsync<JsonElement>("/api/auth/setup-status");
        Assert.False(status.GetProperty("needsSetup").GetBoolean());

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = Assert.Single(await db.Users.ToListAsync());
        Assert.Equal(UserRoles.Admin, user.Role);
        Assert.True(user.IsEmailConfirmed);
        Assert.Equal(me.GetProperty("id").GetGuid(), user.Id);
        Assert.True(Assert.Single(await db.SystemSettings.ToListAsync()).AllowRegistration == true);
    }
}
