using Microsoft.Extensions.DependencyInjection;
using Sindri.Application.Features.Apps;
using Sindri.Core.Abstractions;
using Sindri.Core.Entities;
using Sindri.Core.Enums;
using Sindri.Core.Models;
using Sindri.Infrastructure.Docker;
using Sindri.Infrastructure.Persistence;

namespace Sindri.Tests;

public sealed class AppsRefactoringTests
{
    [Fact]
    public async Task AppsServicesAndControllerResolveFromDi()
    {
        await using var panel = new TestPanel();
        await panel.StartAsync();
        await using var scope = panel.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;

        foreach (var type in new[]
        {
            typeof(AppQueryService), typeof(CreateAppHandler), typeof(AppConfigHandler),
            typeof(ApplyAppConfigHandler), typeof(InstallCatalogAppHandler),
            typeof(AdGuardWireGuardService), typeof(DeleteAppHandler), typeof(MatrixManagementService),
            typeof(IAppHostOperations), typeof(IMatrixHostOperations),
            typeof(DevOpsTools.Api.Features.Apps.AppsController)
        })
        {
            Assert.NotNull(sp.GetRequiredService(type));
        }
    }

    [Fact]
    public void AppsControllerDependsOnlyOnApplicationServices()
    {
        var ctor = Assert.Single(typeof(DevOpsTools.Api.Features.Apps.AppsController).GetConstructors());
        Assert.All(ctor.GetParameters(), p =>
            Assert.Equal(typeof(AppQueryService).Namespace, p.ParameterType.Namespace));
    }

    [Theory]
    [InlineData("my-app", true)]
    [InlineData("My_App", false)]
    public void ValidateFieldsChecksName(string name, bool valid)
    {
        var error = AppValidationHelper.ValidateFields(name, "https://github.com/a/b.git", "main", "Dockerfile",
            null, 8080, null, AppDeploymentMode.Dockerfile, "docker-compose.yml", null, null);
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void ValidateFieldsRejectsBadPortsAndDomain()
    {
        const string repo = "https://github.com/a/b.git";
        Assert.NotNull(AppValidationHelper.ValidateFields("app", repo, "main", "Dockerfile", null, 0, null,
            AppDeploymentMode.Dockerfile, "docker-compose.yml", null, null));
        Assert.NotNull(AppValidationHelper.ValidateFields("app", repo, "main", "Dockerfile", null, 80, 70000,
            AppDeploymentMode.Dockerfile, "docker-compose.yml", null, null));
        Assert.NotNull(AppValidationHelper.ValidateFields("app", repo, "main", "Dockerfile", "not a host", 80, null,
            AppDeploymentMode.Dockerfile, "docker-compose.yml", null, null));
    }

    [Fact]
    public void CatalogUpdateValidationRejectsBadPorts()
    {
        Assert.NotNull(AppValidationHelper.ValidateCatalogUpdateFields(null, null, 0, null));
        Assert.NotNull(AppValidationHelper.ValidateCatalogUpdateFields(null, null, 80, 0));
        Assert.Null(AppValidationHelper.ValidateCatalogUpdateFields(null, null, 80, 8080));
    }

    [Fact]
    public void CatalogAppPredicatesMatchTemplateIds()
    {
        var app = new WebApp { SourceType = "Catalog", TemplateId = AppCatalogRegistry.WgEasyTemplateId };
        Assert.True(AppValidationHelper.IsWgEasyApp(app));
        Assert.False(AppValidationHelper.IsAdGuardHomeApp(app));
        Assert.False(AppValidationHelper.IsCatalogApp(new WebApp { SourceType = "Git" }));
    }

    [Fact]
    public void DeriveHealthReflectsContainerStates()
    {
        Assert.Equal("Unknown", AppQueryService.DeriveHealth(null));
        var ok = new StackContainerStatusDto("a", "a", "running", "Up");
        var bad = new StackContainerStatusDto("b", "b", "exited", "Exited (1)");
        Assert.Equal("Healthy", AppQueryService.DeriveHealth(new AppStackSummaryDto(1, 1, [ok])));
        Assert.Equal("Degraded", AppQueryService.DeriveHealth(new AppStackSummaryDto(1, 2, [ok, bad])));
        Assert.Equal("Stopped", AppQueryService.DeriveHealth(new AppStackSummaryDto(0, 1, [bad])));
    }

    private const string Caddyfile = """
        matrix.example.com {
            reverse_proxy synapse:8008
        }
        """;

    [Fact]
    public void CaddyfileEditorInsertsManagedBlockIdempotently()
    {
        var once = MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(Caddyfile, "matrix.example.com", true)!;
        Assert.Contains(MatrixCaddyfileEditor.BeginMarker, once);
        Assert.Contains("/livekit/jwt/*", once);
        Assert.True(once.IndexOf(MatrixCaddyfileEditor.BeginMarker, StringComparison.Ordinal)
            < once.IndexOf("reverse_proxy synapse", StringComparison.Ordinal));

        var twice = MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(once, "matrix.example.com", true)!;
        Assert.Equal(once, twice);
    }

    [Fact]
    public void CaddyfileEditorRemovesManagedBlockAndHandlesMissingSite()
    {
        var enabled = MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(Caddyfile, "matrix.example.com", true)!;
        var removed = MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(enabled, "matrix.example.com", false)!;
        Assert.DoesNotContain(MatrixCaddyfileEditor.BeginMarker, removed);
        Assert.Contains("reverse_proxy synapse:8008", removed);
        Assert.Null(MatrixCaddyfileEditor.UpdateMatrixRtcCaddyfile(Caddyfile, "other.example.com", true));
    }

    [Theory]
    [InlineData("respond `{x}` 200", 0, 0)]
    [InlineData("handle /a {", 1, 0)]
    [InlineData("}", 0, 1)]
    [InlineData("# comment {", 0, 0)]
    public void CaddyBraceInspectionIgnoresQuotedAndCommentedBraces(string line, int opens, int closes) =>
        Assert.Equal((opens, closes), MatrixCaddyfileEditor.InspectCaddyBraces(line));
}
