using Microsoft.Extensions.DependencyInjection;
using Sindri.Application.BackgroundJobs;
using Sindri.Application.Common;
using Sindri.Application.Features.Alerts;
using Sindri.Application.Features.Apps;
using Sindri.Application.Features.Audit;
using Sindri.Application.Features.Auth;
using Sindri.Application.Features.Backups;
using Sindri.Application.Features.Servers;
using Sindri.Application.Features.Services;

namespace Sindri.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the whole application layer: use-case/handler classes, shared guards,
    /// in-process coordination services and the hosted background workers. The Api layer
    /// (Composition Root) calls this once after <c>AddInfrastructure</c>.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddMemoryCache();

        // Cross-cutting guards / context helpers.
        services.AddScoped<HostAccessGuard>();
        services.AddScoped<ResourceAuthorizationService>();

        // Audit feature.
        services.AddScoped<AuditService>();
        services.AddScoped<IAuditService>(sp => sp.GetRequiredService<AuditService>());
        services.AddScoped<InitialSetupHandler>();
        services.AddScoped<InviteHandler>();
        services.AddScoped<UsersAdminHandler>();
        services.AddScoped<SetupTwoFactorHandler>();
        services.AddScoped<ConfirmTwoFactorHandler>();
        services.AddScoped<DisableTwoFactorHandler>();
        services.AddScoped<RegenerateRecoveryCodesHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<VerifyTwoFactorLoginHandler>();
        services.AddScoped<ResetTwoFactorHandler>();

        // Apps feature.
        services.AddScoped<SyncAppStatusHandler>();
        services.AddScoped<AppQueryService>();
        services.AddScoped<AppUpdateService>();
        services.AddScoped<GitAppDeployment>();
        services.AddScoped<DeployAppHandler>();
        services.AddScoped<CreateAppHandler>();
        services.AddScoped<AppConfigHandler>();
        services.AddScoped<ApplyAppConfigHandler>();
        services.AddScoped<AdGuardWireGuardService>();
        services.AddScoped<DeleteAppHandler>();
        services.AddScoped<InstallCatalogAppHandler>();
        services.AddScoped<MatrixManagementService>();
        services.AddSingleton<AppDeploymentLock>();

        // Servers feature.
        services.AddScoped<ServerSyncService>();
        services.AddSingleton<PanelSourceSettings>();
        services.AddScoped<PanelSourceHandler>();
        services.AddScoped<RedeployPanelHandler>();
        services.AddSingleton<ServerRegistrationLock>();
        services.AddScoped<CheckServerIdentityHandler>();
        services.AddScoped<ServerSetupService>();
        services.AddScoped<ServerProvisioningService>();

        // Backups feature.
        services.AddScoped<BlueprintService>();
        services.AddScoped<BackupAlertService>();
        services.AddScoped<AppBackupService>();
        services.AddScoped<AppBackupRestoreService>();
        services.AddScoped<AppBackupHandler>();
        services.AddScoped<RestoreAppBackupHandler>();
        services.AddSingleton<FullBackupJobRegistry>();
        services.AddScoped<FullBackupService>();
        services.AddScoped<FullBackupHandler>();

        // Alerts feature (shared monitoring state).
        services.AddSingleton<MonitoringControlService>();

        // Managed service link providers.
        services.AddSingleton<IServiceLinkProvider, PostgresServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, MySqlServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, MsSqlServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, MongoDbServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, RedisServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, RabbitMqServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, MinioServiceLinkProvider>();
        services.AddSingleton<IServiceLinkProvider, SeqServiceLinkProvider>();

        // Background workers.
        services.AddHostedService<ServerMonitoringBackgroundService>();
        services.AddHostedService<AppDeploymentWorker>();
        services.AddHostedService<AppUpdateBackgroundService>();
        services.AddHostedService<BackupBackgroundService>();

        return services;
    }
}
