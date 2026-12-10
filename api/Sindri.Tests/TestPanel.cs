using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Sindri.Core.Abstractions;
using Sindri.Core.Entities;
using Sindri.Core.Models;
using Sindri.Infrastructure.Email;
using Sindri.Infrastructure.Ssh;

namespace Sindri.Tests;

internal sealed class TestPanel : IAsyncDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("sindrilab-tests-");
    private WebApplication? app;

    public IServiceProvider Services => app!.Services;
    public string DataPath => Path.Combine(root.FullName, "data");
    public TestSshRunner Ssh { get; } = new();
    public TestEmailSender Email { get; } = new();

    public async Task StartAsync(bool replaceExternalServices = true)
    {
        app = await Program.BuildAsync(new WebApplicationOptions
        {
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            EnvironmentName = "Testing",
            ContentRootPath = root.FullName
        }, builder =>
        {
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:DataDirectory"] = DataPath,
                ["SINDRI_HOST_IP"] = "192.0.2.254",
                ["Logging:LogLevel:Default"] = "Warning"
            });
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        }, services =>
        {
            if (replaceExternalServices)
            {
                services.Replace(ServiceDescriptor.Singleton<ISshRunner>(Ssh));
                services.Replace(ServiceDescriptor.Singleton<IEmailSender>(Email));
            }
        });
        await app.StartAsync();
    }

    public HttpClient CreateClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    })
    {
        BaseAddress = new Uri(Assert.Single(app!.Urls)),
        Timeout = TimeSpan.FromSeconds(15)
    };

    public static object Credentials(string email = "admin@example.test") =>
        new { email, password = "test-password-123", allowRegistration = true };

    public static async Task SetupAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/setup", Credentials());
        response.EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (app is not null)
            {
                try { await app.StopAsync(); }
                finally { await app.DisposeAsync(); }
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}

internal sealed class TestEmailSender : IEmailSender
{
    public string? VerificationToken { get; private set; }

    public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default)
    {
        var match = Regex.Match(htmlBody, @"[?&]token=([^""&<\s]+)");
        VerificationToken = match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : null;
        return Task.CompletedTask;
    }
}

internal sealed class TestSshRunner : ISshRunner
{
    public string DockerOutput { get; init; } = string.Empty;
    public SshCommandResult DockerStatsResult { get; init; } = new(0, "", "");
    public string MetricsOutput { get; init; } = string.Empty;
    public ConcurrentQueue<string> Commands { get; } = new();
    public ConcurrentDictionary<string, string> Files { get; } = new();

    public Task<SshCommandResult> RunCommandAsync(Server server, string command,
        CancellationToken cancellationToken = default, TimeSpan? connectTimeout = null)
    {
        Commands.Enqueue(command);
        if (command.Contains("docker stats --no-stream", StringComparison.Ordinal))
        {
            return Task.FromResult(DockerStatsResult);
        }

        var output = command switch
        {
            SshMachineIdentity.ReadCommand => "1234567890abcdef1234567890abcdef\n",
            _ when command.Contains("docker ps -a", StringComparison.Ordinal) => DockerOutput,
            _ when command.Contains("/proc/stat", StringComparison.Ordinal) => MetricsOutput,
            _ => string.Empty
        };
        return Task.FromResult(new SshCommandResult(0, output, ""));
    }

    public Task<string?> ReadFileAsync(Server server, string remotePath, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task WriteFileAsync(Server server, string remotePath, string content, CancellationToken cancellationToken = default)
    {
        Files[remotePath] = content;
        return Task.CompletedTask;
    }

    public Task WritePrivateFileAsync(Server server, string remotePath, string content, CancellationToken cancellationToken = default)
        => WriteFileAsync(server, remotePath, content, cancellationToken);

    public IAsyncEnumerable<TerminalChunk> StreamCommandAsync(Server server, string command,
        Action<int>? onExitCode = null, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
