using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sindri.Infrastructure.Alerts;
using Sindri.Infrastructure.Backups;
using Sindri.Infrastructure.Docker;
using Sindri.Infrastructure.Email;
using Sindri.Infrastructure.Networking;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string connectionString,
        string keysDirectory)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly("Sindri.Infrastructure")));

        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
            .SetApplicationName("DevOpsTools");

        services.AddSingleton<SecretProtector>();
        services.AddSingleton<ISecretProtector>(
            sp => sp.GetRequiredService<SecretProtector>());

        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        services.AddSingleton<SshClientService>();
        services.AddSingleton<ISshRunner>(sp => sp.GetRequiredService<SshClientService>());
        services.AddSingleton<SshShellService>();
        services.AddSingleton<SshKeyBootstrapService>();

        services.AddSingleton<HostGuardService>();
        services.AddSingleton<GoogleTokenValidator>();
        services.AddSingleton<DockerCommandService>();
        services.AddSingleton<PanelDeployment>();
        services.AddSingleton<PanelProxySetup>();
        services.AddSingleton<TelegramNotificationService>();
        services.AddSingleton<AppStackInspector>();
        services.AddSingleton<AppHostOperations>();
        services.AddSingleton<Sindri.Core.Abstractions.IAppHostOperations>(
            sp => sp.GetRequiredService<AppHostOperations>());
        services.AddSingleton<MatrixHostOperations>();
        services.AddSingleton<Sindri.Core.Abstractions.IMatrixHostOperations>(
            sp => sp.GetRequiredService<MatrixHostOperations>());

        services.AddScoped<SystemSettingsService>();
        services.AddScoped<InitialSetupStore>();
        services.AddScoped<BackupStorageService>();
        services.AddScoped<GoogleDriveOAuthService>();

        services.AddHttpClient();
        services.AddHttpClient(TelegramNotificationService.DeadManSwitchClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient(HostGuardService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SindriLab/1.0");
        });
        services.AddHttpClient<DnsVerificationService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(4);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/dns-json");
        }).ConfigurePrimaryHttpMessageHandler(DnsVerificationService.CreateHandler);
        services.AddHttpClient(nameof(AppImageRegistry), client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddHttpClient(HttpClientNames.GoogleOAuth, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SindriLab/1.0");
        });

        return services;
    }
}
