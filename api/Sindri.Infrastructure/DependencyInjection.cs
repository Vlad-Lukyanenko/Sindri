using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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

        PrivateFileSystemXmlRepository.EnsureDirectoryAndKeyPermissions(keysDirectory);
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("DevOpsTools");

        services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(sp =>
            new ConfigureOptions<KeyManagementOptions>(options =>
            {
                options.XmlRepository = new PrivateFileSystemXmlRepository(
                    new DirectoryInfo(keysDirectory),
                    sp.GetRequiredService<ILoggerFactory>());
            }));

        var dpCertPath = configuration["SINDRI_DP_CERT_PATH"] ?? configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(dpCertPath) && File.Exists(dpCertPath))
        {
            var dpCertPassword = configuration["SINDRI_DP_CERT_PASSWORD"] ?? configuration["DataProtection:CertificatePassword"];
            var cert = X509CertificateLoader.LoadPkcs12FromFile(dpCertPath, dpCertPassword);
            dataProtection.ProtectKeysWithCertificate(cert);
        }
        else if (OperatingSystem.IsWindows())
        {
            dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }

        services.AddSingleton<SecretProtector>();
        services.AddSingleton<ISecretProtector>(
            sp => sp.GetRequiredService<SecretProtector>());
        services.AddSingleton<ITotpService, TotpService>();
        services.AddSingleton<ITwoFactorChallengeTokenService, TwoFactorChallengeTokenService>();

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
        }).ConfigurePrimaryHttpMessageHandler(sp =>
            SafeHttpHandlerFactory.Create(sp.GetRequiredService<HostGuardService>()));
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
