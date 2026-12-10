using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Infrastructure.Ssh;

namespace DevOpsTools.Api.Features.Services;

public record DatabaseEnsureResult(bool Success, bool Created, string? Message = null);

public interface IServiceLinkProvider
{
    string ServiceType { get; }
    bool SupportsCustomDatabase { get; }
    bool AutoCreatesDatabase { get; }
    bool SupportsRedisDbIndex { get; }

    string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo);

    List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex);

    Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct);
}

internal static class ServiceLinkHelpers
{
    public static string GetCredential(ServiceConnectionInfoDto info, string label, string fallback = "") =>
        info.Credentials.FirstOrDefault(c => string.Equals(c.Label, label, StringComparison.OrdinalIgnoreCase))?.Value
        ?? fallback;

    public static string EscapeBashSingleQuote(string value) =>
        value.Replace("'", "'\\''");
}

public sealed class PostgresServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "postgres";
    public bool SupportsCustomDatabase => true;
    public bool AutoCreatesDatabase => true;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) =>
        ServiceLinkHelpers.GetCredential(connectionInfo, "Database", "appdb");

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var user = ServiceLinkHelpers.GetCredential(connectionInfo, "Username", "postgres");
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Password");
        var db = string.IsNullOrWhiteSpace(databaseName) ? GetDefaultDatabaseName(connectionInfo) ?? "appdb" : databaseName.Trim();
        var container = service.InstanceName;

        var escapedUser = Uri.EscapeDataString(user);
        var escapedPass = Uri.EscapeDataString(pass);
        var escapedDb = Uri.EscapeDataString(db);

        return
        [
            new(
                "uri",
                "URI (DATABASE_URL)",
                $"DATABASE_URL=postgresql://{escapedUser}:{escapedPass}@{container}:5432/{escapedDb}"),
            new(
                "dotnet",
                ".NET (Npgsql)",
                $"ConnectionStrings__DefaultConnection=Host={container};Port=5432;Database={db};Username={user};Password={pass}")
        ];
    }

    public async Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct)
    {
        var user = ServiceLinkHelpers.EscapeBashSingleQuote(
            ServiceLinkHelpers.GetCredential(connectionInfo, "Username", "postgres"));
        var pass = ServiceLinkHelpers.EscapeBashSingleQuote(
            ServiceLinkHelpers.GetCredential(connectionInfo, "Password"));
        var prefix = DockerCommandService.DockerPrefix(server);
        var container = service.InstanceName;

        var cmd = $"{prefix}docker exec -e PGPASSWORD='{pass}' '{container}' psql -U '{user}' -d postgres -tc \"SELECT 1 FROM pg_database WHERE datname = '{databaseName}'\" | grep -q 1 " +
                  $"|| {prefix}docker exec -e PGPASSWORD='{pass}' '{container}' psql -U '{user}' -d postgres -c 'CREATE DATABASE \"{databaseName}\";'";

        var result = await ssh.RunCommandAsync(server, cmd, ct);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"Failed to create PostgreSQL database '{databaseName}' (exit {result.ExitCode})."
                : result.StdErr.Trim();
            return new DatabaseEnsureResult(false, false, err);
        }

        return new DatabaseEnsureResult(true, true, $"Database '{databaseName}' is ready on {container}.");
    }
}

public sealed class MySqlServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "mysql";
    public bool SupportsCustomDatabase => true;
    public bool AutoCreatesDatabase => true;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) =>
        ServiceLinkHelpers.GetCredential(connectionInfo, "Database", "app_db");

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Password");
        var db = string.IsNullOrWhiteSpace(databaseName) ? GetDefaultDatabaseName(connectionInfo) ?? "app_db" : databaseName.Trim();
        var container = service.InstanceName;

        var escapedPass = Uri.EscapeDataString(pass);
        var escapedDb = Uri.EscapeDataString(db);

        return
        [
            new(
                "uri",
                "URI (DATABASE_URL)",
                $"DATABASE_URL=mysql://root:{escapedPass}@{container}:3306/{escapedDb}"),
            new(
                "dotnet",
                ".NET (MySqlConnector)",
                $"ConnectionStrings__DefaultConnection=Server={container};Port=3306;Database={db};Uid=root;Pwd={pass};")
        ];
    }

    public async Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct)
    {
        var pass = ServiceLinkHelpers.EscapeBashSingleQuote(
            ServiceLinkHelpers.GetCredential(connectionInfo, "Password"));
        var prefix = DockerCommandService.DockerPrefix(server);
        var container = service.InstanceName;

        var cmd = $"{prefix}docker exec -e MYSQL_PWD='{pass}' '{container}' mysql -u root -e 'CREATE DATABASE IF NOT EXISTS `{databaseName}`;'";

        var result = await ssh.RunCommandAsync(server, cmd, ct);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? $"Failed to create MySQL database '{databaseName}' (exit {result.ExitCode})."
                : result.StdErr.Trim();
            return new DatabaseEnsureResult(false, false, err);
        }

        return new DatabaseEnsureResult(true, true, $"Database '{databaseName}' is ready on {container}.");
    }
}

public sealed class MsSqlServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "mssql";
    public bool SupportsCustomDatabase => true;
    public bool AutoCreatesDatabase => true;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) =>
        ServiceLinkHelpers.GetCredential(connectionInfo, "Database", "master");

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Password");
        var db = string.IsNullOrWhiteSpace(databaseName) ? GetDefaultDatabaseName(connectionInfo) ?? "master" : databaseName.Trim();
        var container = service.InstanceName;
        var connStr = $"Server={container},1433;Database={db};User Id=sa;Password={pass};TrustServerCertificate=True;";

        return
        [
            new(
                "dotnet",
                ".NET (SqlClient)",
                $"ConnectionStrings__DefaultConnection={connStr}"),
            new(
                "connstr",
                "Connection String (MSSQL_CONNECTION_STRING)",
                $"MSSQL_CONNECTION_STRING={connStr}")
        ];
    }

    public async Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct)
    {
        if (string.Equals(databaseName, "master", StringComparison.OrdinalIgnoreCase))
        {
            return new DatabaseEnsureResult(true, false, "Using built-in 'master' database.");
        }

        var pass = ServiceLinkHelpers.EscapeBashSingleQuote(
            ServiceLinkHelpers.GetCredential(connectionInfo, "Password"));
        var prefix = DockerCommandService.DockerPrefix(server);
        var container = service.InstanceName;

        var cmd = $"{prefix}docker exec '{container}' /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P '{pass}' -C -Q \"IF DB_ID(N'{databaseName}') IS NULL CREATE DATABASE [{databaseName}];\"";

        var result = await ssh.RunCommandAsync(server, cmd, ct);
        if (result.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(result.StdErr)
                ? string.IsNullOrWhiteSpace(result.StdOut)
                    ? $"Failed to create SQL Server database '{databaseName}' (exit {result.ExitCode})."
                    : result.StdOut.Trim()
                : result.StdErr.Trim();
            return new DatabaseEnsureResult(false, false, err);
        }

        return new DatabaseEnsureResult(true, true, $"Database '{databaseName}' is ready on {container}.");
    }
}

public sealed class MongoDbServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "mongodb";
    public bool SupportsCustomDatabase => true;
    public bool AutoCreatesDatabase => false;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) => "app_db";

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var user = ServiceLinkHelpers.GetCredential(connectionInfo, "Root Username", "admin");
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Root Password");
        var db = string.IsNullOrWhiteSpace(databaseName) ? "app_db" : databaseName.Trim();
        var container = service.InstanceName;

        var escapedUser = Uri.EscapeDataString(user);
        var escapedPass = Uri.EscapeDataString(pass);
        var escapedDb = Uri.EscapeDataString(db);
        var uri = $"mongodb://{escapedUser}:{escapedPass}@{container}:27017/{escapedDb}?authSource=admin";

        return
        [
            new("uri", "URI (MONGODB_URI)", $"MONGODB_URI={uri}"),
            new("dotnet", ".NET (MongoDB)", $"ConnectionStrings__MongoDb={uri}")
        ];
    }

    public Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct) =>
        Task.FromResult(new DatabaseEnsureResult(true, false));
}

public sealed class RedisServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "redis";
    public bool SupportsCustomDatabase => false;
    public bool AutoCreatesDatabase => false;
    public bool SupportsRedisDbIndex => true;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) => null;

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Password");
        var dbIdx = Math.Clamp(redisDbIndex ?? 0, 0, 15);
        var container = service.InstanceName;
        var escapedPass = Uri.EscapeDataString(pass);

        return
        [
            new("uri", "URI (REDIS_URL)", $"REDIS_URL=redis://:{escapedPass}@{container}:6379/{dbIdx}"),
            new("dotnet", ".NET (StackExchange.Redis)", $"ConnectionStrings__Redis={container}:6379,password={pass},defaultDatabase={dbIdx}")
        ];
    }

    public Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct) =>
        Task.FromResult(new DatabaseEnsureResult(true, false));
}

public sealed class RabbitMqServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "rabbitmq";
    public bool SupportsCustomDatabase => false;
    public bool AutoCreatesDatabase => false;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) => null;

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var user = ServiceLinkHelpers.GetCredential(connectionInfo, "Username", "admin");
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Password");
        var container = service.InstanceName;
        var uri = $"amqp://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(pass)}@{container}:5672/";

        return
        [
            new("amqp", "AMQP URI (RABBITMQ_URL)", $"RABBITMQ_URL={uri}"),
            new("dotnet", ".NET (RabbitMQ)", $"ConnectionStrings__RabbitMq={uri}")
        ];
    }

    public Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct) =>
        Task.FromResult(new DatabaseEnsureResult(true, false));
}

public sealed class MinioServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "minio";
    public bool SupportsCustomDatabase => false;
    public bool AutoCreatesDatabase => false;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) => null;

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var user = ServiceLinkHelpers.GetCredential(connectionInfo, "Root User / Access Key", "minioadmin");
        var pass = ServiceLinkHelpers.GetCredential(connectionInfo, "Root Password / Secret Key");
        var container = service.InstanceName;

        return
        [
            new(
                "s3",
                "S3 / MinIO Env Vars",
                $"S3_ENDPOINT=http://{container}:9000\nS3_ACCESS_KEY={user}\nS3_SECRET_KEY={pass}")
        ];
    }

    public Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct) =>
        Task.FromResult(new DatabaseEnsureResult(true, false));
}

public sealed class SeqServiceLinkProvider : IServiceLinkProvider
{
    public string ServiceType => "seq";
    public bool SupportsCustomDatabase => false;
    public bool AutoCreatesDatabase => false;
    public bool SupportsRedisDbIndex => false;

    public string? GetDefaultDatabaseName(ServiceConnectionInfoDto connectionInfo) => null;

    public List<ServiceLinkPresetOptionDto> BuildPresets(
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string? databaseName,
        int? redisDbIndex)
    {
        var container = service.InstanceName;

        return
        [
            new("url", "Seq Server URL", $"SEQ_URL=http://{container}:80")
        ];
    }

    public Task<DatabaseEnsureResult> EnsureDatabaseAsync(
        Server server,
        DeployedService service,
        ServiceConnectionInfoDto connectionInfo,
        string databaseName,
        SshClientService ssh,
        CancellationToken ct) =>
        Task.FromResult(new DatabaseEnsureResult(true, false));
}
