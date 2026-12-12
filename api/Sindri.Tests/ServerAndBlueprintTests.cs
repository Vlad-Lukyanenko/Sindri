using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sindri.Core.Enums;
using Sindri.Core.Models;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;

namespace Sindri.Tests;

public sealed class ServerAndBlueprintTests
{
    [Fact]
    public async Task DuplicateAddressesAndMachineIdsAreScopedToTheOwner()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var owner = panel.CreateClient();
        using var other = panel.CreateClient();
        await TestPanel.SetupAsync(owner);

        var first = await CreateServerAsync(owner, " 192.0.2.10 ");
        Assert.Equal("192.0.2.10", first.Host);
        await AssertDuplicateAsync(owner, "192.0.2.10", first.Id);
        await AssertDuplicateAsync(owner, "192.0.2.11", first.Id);

        var credentials = TestPanel.Credentials("other@example.test");
        using var registration = await other.PostAsJsonAsync("/api/auth/register", credentials);
        registration.EnsureSuccessStatusCode();
        Assert.NotNull(panel.Email.VerificationToken);
        using var verification = await other.PostAsJsonAsync("/api/auth/verify-email",
            new { token = panel.Email.VerificationToken });
        verification.EnsureSuccessStatusCode();
        using var login = await other.PostAsJsonAsync("/api/auth/login", credentials);
        login.EnsureSuccessStatusCode();
        var me = await other.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(UserRoles.User, me.GetProperty("role").GetString());

        var second = await CreateServerAsync(other, first.Host);
        Assert.NotEqual(first.Id, second.Id);
        using var foreignCard = await other.GetAsync($"/api/servers/{first.Id}");
        Assert.Equal(HttpStatusCode.NotFound, foreignCard.StatusCode);
        await AssertDuplicateAsync(other, "192.0.2.11", second.Id);
        Assert.Equal(second.Id, Assert.Single((await other.GetFromJsonAsync<ServerDto[]>("/api/servers"))!).Id);
    }

    [Fact]
    public async Task HostnameComparisonIgnoresCaseAndSurroundingWhitespace()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);
        var first = await CreateServerAsync(client, " Lab-Node.Example.Test ");
        Assert.Equal("lab-node.example.test", first.Host);
        await AssertDuplicateAsync(client, "LAB-NODE.example.TEST", first.Id);
    }

    [Fact]
    public async Task PanelSourceRejectsInvalidInputAndExportsNullForOfficialSource()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);
        var first = await CreateServerAsync(client, "192.0.2.10");
        var sourcePath = $"/api/servers/{first.Id}/self-host/source";
        const string customRepo = "https://git.example.test/team/panel.git";

        using var invalidRepo = await client.PutAsJsonAsync(sourcePath,
            new { repoUrl = "https://git.example.test/team/panel (copy).git", branch = "release" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRepo.StatusCode);
        foreach (var repoUrl in new[] { customRepo, first.OfficialRepoUrl, null })
        {
            using var invalidBranch = await client.PutAsJsonAsync(sourcePath,
                new { repoUrl, branch = "release;candidate" });
            Assert.Equal(HttpStatusCode.BadRequest, invalidBranch.StatusCode);
        }

        using var custom = await client.PutAsJsonAsync(sourcePath,
            new { repoUrl = customRepo, branch = "release/stable" });
        custom.EnsureSuccessStatusCode();
        Assert.Equal(customRepo, (await custom.Content.ReadFromJsonAsync<PanelSourceDto>())!.CustomRepoUrl);
        using var official = await client.PutAsJsonAsync(sourcePath,
            new { repoUrl = first.OfficialRepoUrl, branch = "main" });
        official.EnsureSuccessStatusCode();

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var server = await db.Servers.SingleAsync();
        Assert.Null(server.PanelRepoUrl);
        Assert.Null(server.PanelBranch);

        const string exportPassphrase = "super-secret-passphrase-123";
        using var response = await client.PostAsJsonAsync("/api/backups/blueprint/export",
            new { passphrase = exportPassphrase });
        response.EnsureSuccessStatusCode();
        Assert.Equal("sindri-blueprint.json", response.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var encryptedText = await response.Content.ReadAsStringAsync();
        Assert.True(BlueprintCrypto.LooksEncrypted(encryptedText));
        var decryptedJson = BlueprintCrypto.Decrypt(encryptedText, exportPassphrase);
        using var parsed = JsonDocument.Parse(decryptedJson);
        var exported = Assert.Single(parsed.RootElement.GetProperty("servers").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, exported.GetProperty("panelRepoUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, exported.GetProperty("panelBranch").ValueKind);
    }

    [Fact]
    public async Task BlueprintPreviewsAndDeploysCatalogAppWithEmptyDockerfile()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        using var client = panel.CreateClient();
        await TestPanel.SetupAsync(client);
        var json = """
            {
              "schemaVersion": 1,
              "exportedAt": "2026-01-01T00:00:00Z",
              "servers": [{
                "name": "Lab", "host": "192.0.2.10", "port": 22, "username": "root",
                "privateKey": "test-key-not-sent-over-ssh", "dockerInstalled": true,
                "apps": [{
                  "name": "uptime", "sourceType": "Catalog", "templateId": "uptime-kuma",
                  "dockerfilePath": "", "deploymentMode": "GitCompose",
                  "internalPort": 3001, "hostPort": 3001, "extraPorts": [], "images": [],
                  "envContent": "", "repoUrl": "", "branch": ""
                }]
              }]
            }
            """;

        using var previewForm = BlueprintForm(json);
        using var preview = await client.PostAsync("/api/backups/blueprint/preview", previewForm);
        preview.EnsureSuccessStatusCode();
        var doc = (await preview.Content.ReadFromJsonAsync<BlueprintPreviewDto>())!;
        Assert.Equal("uptime", Assert.Single(Assert.Single(doc.Servers).Apps).Name);
        Assert.Empty(panel.Ssh.Commands);

        using var importForm = BlueprintForm(json);
        importForm.Add(new StringContent("true"), "deploy");
        using var import = await client.PostAsync("/api/backups/blueprint/import", importForm);
        import.EnsureSuccessStatusCode();
        var result = (await import.Content.ReadFromJsonAsync<BlueprintImportResultDto>())!;
        Assert.Empty(result.Warnings);
        Assert.Equal(1, result.CreatedServers);
        Assert.Equal(1, result.CreatedApps);
        Assert.Equal(1, result.DeployedApps);

        await using var scope = panel.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var app = await db.WebApps.SingleAsync();
        Assert.Equal("Catalog", app.SourceType);
        Assert.Equal(AppDeploymentMode.InlineCompose, app.DeploymentMode);
        Assert.Empty(app.DockerfilePath);
        Assert.Null((await db.Servers.SingleAsync()).PanelRepoUrl);
        Assert.Contains("image:", panel.Ssh.Files["/opt/devopstools/apps/uptime/docker-compose.yml"]);
        Assert.Contains(panel.Ssh.Commands, command => command.Contains("up -d --no-build", StringComparison.Ordinal));
        Assert.DoesNotContain(panel.Ssh.Commands, command => command.Contains("docker build", StringComparison.Ordinal));
    }

    private static MultipartFormDataContent BlueprintForm(string json)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(json, Encoding.UTF8, "application/json"), "file", "sindri-blueprint.json");
        return form;
    }

    private static object ServerRequest(string host) =>
        new { name = "Lab node", host, port = 22, username = "root", privateKey = "test-key" };

    private static async Task<ServerDto> CreateServerAsync(HttpClient client, string host)
    {
        using var response = await client.PostAsJsonAsync("/api/servers", ServerRequest(host));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ServerDto>())!;
    }

    private static async Task AssertDuplicateAsync(HttpClient client, string host, Guid expectedId)
    {
        using var response = await client.PostAsJsonAsync("/api/servers", ServerRequest(host));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var duplicate = await response.Content.ReadFromJsonAsync<DuplicateServer>();
        Assert.Equal("DUPLICATE_SERVER", duplicate!.Code);
        Assert.Equal(expectedId, duplicate.ExistingServerId);
    }
}
