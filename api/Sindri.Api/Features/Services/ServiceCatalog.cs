using System.Security.Cryptography;
using System.Text;

namespace DevOpsTools.Api.Features.Services;

public record GeneratedServiceDeployment(
    string ComposeYaml,
    ServiceConnectionInfoDto ConnectionInfo,
    string? SeqRawAdminPassword = null);

public static class ServiceCatalog
{
    private static readonly List<CatalogServiceDto> Services =
    [
        // Databases
        new(
            Id: "postgres",
            Name: "PostgreSQL 17",
            MinCpuCores: 0.5,
            MinRamMb: 256,
            MinDiskGb: 5,
            Category: "Relational Database",
            Group: "Databases",
            SortOrder: 1,
            Image: "postgres:17-alpine",
            Description: "Reliable open-source relational database with persistent storage.",
            DefaultInstanceName: "pg-main",
            DefaultPorts: [5432],
            Fields:
            [
                new("HostPort", "Host Port", "number", "5432"),
                new("Database", "Database Name", "text", "appdb"),
                new("Username", "Username", "text", "postgres"),
                new("Password", "Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },
        new(
            Id: "mysql",
            Name: "MySQL 8",
            MinCpuCores: 1,
            MinRamMb: 512,
            MinDiskGb: 5,
            Category: "Relational Database",
            Group: "Databases",
            SortOrder: 2,
            Image: "mysql:8.4",
            Description: "Popular open-source relational database with persistent storage.",
            DefaultInstanceName: "mysql-main",
            DefaultPorts: [3306],
            Fields:
            [
                new("HostPort", "Host Port", "number", "3306"),
                new("Database", "Database Name", "text", "app_db"),
                new("Password", "Root Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },
        new(
            Id: "mssql",
            Name: "MS SQL Server 2022",
            MinCpuCores: 2,
            MinRamMb: 2048,
            MinDiskGb: 10,
            Category: "Relational Database",
            Group: "Databases",
            SortOrder: 3,
            Image: "mcr.microsoft.com/mssql/server:2022-latest",
            Description: "Microsoft SQL Server 2022 Express with persistent storage.",
            DefaultInstanceName: "mssql-main",
            DefaultPorts: [1433],
            Fields:
            [
                new("HostPort", "Host Port", "number", "1433"),
                new("Database", "Default Database", "text", "master"),
                new("Password", "SA Password", "password", "", Required: true, AutoGeneratePassword: true, Placeholder: "Min 12 chars: A-Z, a-z, 0-9, !@#%^&*_-")
            ]),
        new(
            Id: "mongodb",
            Name: "MongoDB 8",
            MinCpuCores: 1,
            MinRamMb: 512,
            MinDiskGb: 5,
            Category: "Document Database",
            Group: "Databases",
            SortOrder: 4,
            Image: "mongo:8",
            Description: "Flexible NoSQL document database with persistent storage and authentication.",
            DefaultInstanceName: "mongo-main",
            DefaultPorts: [27017],
            Fields:
            [
                new("HostPort", "Host Port", "number", "27017"),
                new("Username", "Root Username", "text", "admin"),
                new("Password", "Root Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },

        // Cache & Messaging
        new(
            Id: "redis",
            Name: "Redis 7",
            MinCpuCores: 0.5,
            MinRamMb: 128,
            MinDiskGb: 2,
            Category: "Cache / Store",
            Group: "Cache & Messaging",
            SortOrder: 5,
            Image: "redis:7-alpine",
            Description: "In-memory data store with AOF persistence and password auth.",
            DefaultInstanceName: "redis-main",
            DefaultPorts: [6379],
            Fields:
            [
                new("HostPort", "Host Port", "number", "6379"),
                new("Password", "Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },
        new(
            Id: "rabbitmq",
            Name: "RabbitMQ 4 (Management)",
            MinCpuCores: 0.5,
            MinRamMb: 256,
            MinDiskGb: 2,
            Category: "Message Broker",
            Group: "Cache & Messaging",
            SortOrder: 6,
            Image: "rabbitmq:4-management-alpine",
            Description: "AMQP message broker with built-in Management Web UI.",
            DefaultInstanceName: "rmq-main",
            DefaultPorts: [5672, 15672],
            Fields:
            [
                new("AmqpPort", "AMQP Port", "number", "5672"),
                new("ManagementPort", "Management UI Port", "number", "15672"),
                new("Username", "Username", "text", "admin"),
                new("Password", "Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },

        // Storage & Observability
        new(
            Id: "minio",
            Name: "MinIO (S3 Storage)",
            MinCpuCores: 1,
            MinRamMb: 512,
            MinDiskGb: 10,
            Category: "Object Storage",
            Group: "Storage & Observability",
            SortOrder: 7,
            Image: "minio/minio:latest",
            Description: "High-performance S3-compatible object storage with Web Console.",
            DefaultInstanceName: "minio-main",
            DefaultPorts: [9000, 9001],
            Fields:
            [
                new("ApiPort", "S3 API Port", "number", "9000"),
                new("ConsolePort", "Console UI Port", "number", "9001"),
                new("RootUser", "Root User", "text", "minioadmin"),
                new("RootPassword", "Root Password", "password", "", Required: true, AutoGeneratePassword: true)
            ]) { Architectures = ["amd64", "arm64"] },
        new(
            Id: "seq",
            Name: "Seq (Structured Logs)",
            MinCpuCores: 2,
            MinRamMb: 2048,
            MinDiskGb: 10,
            Category: "Observability",
            Group: "Storage & Observability",
            SortOrder: 8,
            Image: "datalust/seq:latest",
            Description: "Centralized structured log server for .NET, Serilog, and OpenTelemetry.",
            DefaultInstanceName: "seq-main",
            DefaultPorts: [5341],
            Fields:
            [
                new("HostPort", "HTTP / Ingestion Port", "number", "5341"),
                new("AdminPassword", "Admin Password", "password", "", Required: false, AutoGeneratePassword: true, Placeholder: "Optional admin password")
            ]) { Architectures = ["amd64", "arm64"] }
    ];

    public static IReadOnlyList<CatalogServiceDto> GetAll() =>
        Services.OrderBy(s => s.SortOrder).ToList();

    public static CatalogServiceDto? GetById(string serviceType) =>
        Services.FirstOrDefault(s => string.Equals(s.Id, serviceType, StringComparison.OrdinalIgnoreCase));

    public static GeneratedServiceDeployment Generate(
        Guid serviceId,
        string serviceType,
        string instanceName,
        string serverHost,
        Dictionary<string, string> parameters,
        string? seqPasswordHash = null)
    {
        var template = GetById(serviceType)
            ?? throw new ArgumentException($"Unknown service type '{serviceType}'.");

        if (!InstanceNameValidator.IsValid(instanceName))
        {
            throw new ArgumentException("Instance name must match ^[a-z0-9-]+$ and cannot start or end with '-'.");
        }

        var volumeName = $"{instanceName}_data";
        var labels = BuildLabelsBlock(template.Id, instanceName);

        return template.Id switch
        {
            "postgres" => GeneratePostgres(serviceId, template, instanceName, serverHost, volumeName, labels, parameters),
            "rabbitmq" => GenerateRabbitMq(serviceId, template, instanceName, serverHost, volumeName, labels, parameters),
            "redis" => GenerateRedis(serviceId, template, instanceName, serverHost, volumeName, labels, parameters),
            "minio" => GenerateMinio(serviceId, template, instanceName, serverHost, volumeName, labels, parameters),
            "seq" => GenerateSeq(serviceId, template, instanceName, serverHost, volumeName, labels, parameters, seqPasswordHash),
            "mongodb" => GenerateMongoDb(serviceId, template, instanceName, serverHost, labels, parameters),
            "mysql" => GenerateMySql(serviceId, template, instanceName, serverHost, labels, parameters),
            "mssql" => GenerateMsSql(serviceId, template, instanceName, serverHost, labels, parameters),
            _ => throw new ArgumentException($"Unsupported service type '{serviceType}'.")
        };
    }

    private static GeneratedServiceDeployment GeneratePostgres(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string volumeName,
        string labels,
        Dictionary<string, string> p)
    {
        var port = ParsePort(p, "HostPort", 5432);
        var db = GetRequired(p, "Database", "appdb");
        var user = GetRequired(p, "Username", "postgres");
        var pass = GetRequired(p, "Password");

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{port}:5432"
                environment:
                  POSTGRES_DB: {YamlQuote(db)}
                  POSTGRES_USER: {YamlQuote(user)}
                  POSTGRES_PASSWORD: {YamlQuote(pass)}
                volumes:
                  - {volumeName}:/var/lib/postgresql/data
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true

            volumes:
              {volumeName}:
            """;

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("Npgsql / .NET Connection String", $"Host={host};Port={port};Database={db};Username={user};Password={pass}", IsSecret: true),
                new("PostgreSQL URI", $"postgresql://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(pass)}@{host}:{port}/{Uri.EscapeDataString(db)}", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("Port", port.ToString()),
                new("Database", db),
                new("Username", user),
                new("Password", pass, IsSecret: true)
            ],
            Urls: []);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateRabbitMq(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string volumeName,
        string labels,
        Dictionary<string, string> p)
    {
        var amqpPort = ParsePort(p, "AmqpPort", 5672);
        var mgmtPort = ParsePort(p, "ManagementPort", 15672);
        var user = GetRequired(p, "Username", "admin");
        var pass = GetRequired(p, "Password");

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{amqpPort}:5672"
                  - "{mgmtPort}:15672"
                environment:
                  RABBITMQ_DEFAULT_USER: {YamlQuote(user)}
                  RABBITMQ_DEFAULT_PASS: {YamlQuote(pass)}
                volumes:
                  - {volumeName}:/var/lib/rabbitmq
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true

            volumes:
              {volumeName}:
            """;

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("AMQP Connection String", $"amqp://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(pass)}@{host}:{amqpPort}/", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("AMQP Port", amqpPort.ToString()),
                new("Management Port", mgmtPort.ToString()),
                new("Username", user),
                new("Password", pass, IsSecret: true)
            ],
            Urls:
            [
                new("Management Web UI", $"http://{host}:{mgmtPort}", IsUrl: true)
            ]);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateRedis(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string volumeName,
        string labels,
        Dictionary<string, string> p)
    {
        var port = ParsePort(p, "HostPort", 6379);
        var pass = GetRequired(p, "Password");

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                command: ["redis-server", "--appendonly", "yes", "--requirepass", {YamlDoubleQuote(pass)}]
                ports:
                  - "{port}:6379"
                volumes:
                  - {volumeName}:/data
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true

            volumes:
              {volumeName}:
            """;

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("StackExchange.Redis Connection String", $"{host}:{port},password={pass}", IsSecret: true),
                new("Redis URI", $"redis://:{Uri.EscapeDataString(pass)}@{host}:{port}", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("Port", port.ToString()),
                new("Password", pass, IsSecret: true)
            ],
            Urls: []);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateMinio(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string volumeName,
        string labels,
        Dictionary<string, string> p)
    {
        var apiPort = ParsePort(p, "ApiPort", 9000);
        var consolePort = ParsePort(p, "ConsolePort", 9001);
        var rootUser = GetRequired(p, "RootUser", "minioadmin");
        var rootPass = GetRequired(p, "RootPassword");

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                command: server /data --console-address ":9001"
                ports:
                  - "{apiPort}:9000"
                  - "{consolePort}:9001"
                environment:
                  MINIO_ROOT_USER: {YamlQuote(rootUser)}
                  MINIO_ROOT_PASSWORD: {YamlQuote(rootPass)}
                volumes:
                  - {volumeName}:/data
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true

            volumes:
              {volumeName}:
            """;

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("S3 API Endpoint", $"http://{host}:{apiPort}")
            ],
            Credentials:
            [
                new("Root User / Access Key", rootUser),
                new("Root Password / Secret Key", rootPass, IsSecret: true)
            ],
            Urls:
            [
                new("S3 API Endpoint", $"http://{host}:{apiPort}", IsUrl: true),
                new("MinIO Console UI", $"http://{host}:{consolePort}", IsUrl: true)
            ]);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateSeq(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string volumeName,
        string labels,
        Dictionary<string, string> p,
        string? seqPasswordHash)
    {
        var port = ParsePort(p, "HostPort", 5341);
        p.TryGetValue("AdminPassword", out var adminPassword);
        adminPassword = adminPassword?.Trim() ?? string.Empty;

        var envLines = new StringBuilder();
        envLines.AppendLine("      ACCEPT_EULA: \"Y\"");
        if (!string.IsNullOrEmpty(seqPasswordHash))
        {
            envLines.AppendLine($"      SEQ_FIRSTRUN_ADMINPASSWORDHASH: {YamlQuote(seqPasswordHash)}");
        }
        else if (string.IsNullOrEmpty(adminPassword))
        {
            envLines.AppendLine("      SEQ_FIRSTRUN_NOAUTHENTICATION: \"True\"");
        }

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{port}:80"
                environment:
            {envLines.ToString().TrimEnd()}
                volumes:
                  - {volumeName}:/data
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true

            volumes:
              {volumeName}:
            """;

        var credentials = new List<ConnectionEntryDto>
        {
            new("Host", host),
            new("Port", port.ToString())
        };

        if (!string.IsNullOrEmpty(adminPassword))
        {
            credentials.Add(new("Admin Username", "admin"));
            credentials.Add(new("Admin Password", adminPassword, IsSecret: true));
        }

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("Ingestion / Server URL", $"http://{host}:{port}")
            ],
            Credentials: credentials,
            Urls:
            [
                new("Seq Web UI & Ingestion", $"http://{host}:{port}", IsUrl: true)
            ]);

        return new GeneratedServiceDeployment(yaml, conn, SeqRawAdminPassword: adminPassword);
    }

    private static GeneratedServiceDeployment GenerateMongoDb(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string labels,
        Dictionary<string, string> p)
    {
        var port = ParsePort(p, "HostPort", 27017);
        var user = GetRequired(p, "Username", "admin");
        var pass = p.TryGetValue("Password", out var rawPass) && !string.IsNullOrWhiteSpace(rawPass)
            ? rawPass.Trim()
            : GenerateRandomPassword(20);

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{port}:27017"
                environment:
                  MONGO_INITDB_ROOT_USERNAME: {YamlQuote(user)}
                  MONGO_INITDB_ROOT_PASSWORD: {YamlQuote(pass)}
                volumes:
                  - /opt/devopstools/services/{instanceName}/data:/data/db
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true
            """;

        var escapedUser = Uri.EscapeDataString(user);
        var escapedPass = Uri.EscapeDataString(pass);

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("MongoDB External URI", $"mongodb://{escapedUser}:{escapedPass}@{host}:{port}/?authSource=admin", IsSecret: true),
                new("MongoDB Internal URI (Docker Network)", $"mongodb://{escapedUser}:{escapedPass}@{instanceName}:27017/?authSource=admin", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("Port", port.ToString()),
                new("Internal Host", instanceName),
                new("Root Username", user),
                new("Root Password", pass, IsSecret: true)
            ],
            Urls: []);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateMySql(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string labels,
        Dictionary<string, string> p)
    {
        var port = ParsePort(p, "HostPort", 3306);
        var db = GetRequired(p, "Database", "app_db");
        var pass = p.TryGetValue("Password", out var rawPass) && !string.IsNullOrWhiteSpace(rawPass)
            ? rawPass.Trim()
            : GenerateRandomPassword(20);

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{port}:3306"
                environment:
                  MYSQL_ROOT_PASSWORD: {YamlQuote(pass)}
                  MYSQL_DATABASE: {YamlQuote(db)}
                volumes:
                  - /opt/devopstools/services/{instanceName}/data:/var/lib/mysql
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true
            """;

        var escapedPass = Uri.EscapeDataString(pass);
        var escapedDb = Uri.EscapeDataString(db);

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new("MySQL External URI", $"mysql://root:{escapedPass}@{host}:{port}/{escapedDb}", IsSecret: true),
                new("MySQL Internal URI (Docker Network)", $"mysql://root:{escapedPass}@{instanceName}:3306/{escapedDb}", IsSecret: true),
                new(".NET / MySqlConnector (External)", $"Server={host};Port={port};Database={db};Uid=root;Pwd={pass};", IsSecret: true),
                new(".NET / MySqlConnector (Internal)", $"Server={instanceName};Port=3306;Database={db};Uid=root;Pwd={pass};", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("Port", port.ToString()),
                new("Internal Host", instanceName),
                new("Database", db),
                new("Username", "root"),
                new("Password", pass, IsSecret: true)
            ],
            Urls: []);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static GeneratedServiceDeployment GenerateMsSql(
        Guid serviceId,
        CatalogServiceDto template,
        string instanceName,
        string host,
        string labels,
        Dictionary<string, string> p)
    {
        var port = ParsePort(p, "HostPort", 1433);
        var db = GetRequired(p, "Database", "master");
        var pass = p.TryGetValue("Password", out var rawPass) && !string.IsNullOrWhiteSpace(rawPass)
            ? rawPass.Trim()
            : GenerateComplexPassword(16);

        var yaml = $"""
            services:
              {instanceName}:
                image: {template.Image}
                container_name: {instanceName}
                restart: unless-stopped
                ports:
                  - "{port}:1433"
                environment:
                  ACCEPT_EULA: "Y"
                  MSSQL_SA_PASSWORD: {YamlQuote(pass)}
                  MSSQL_PID: "Express"
                volumes:
                  - /opt/devopstools/services/{instanceName}/data:/var/opt/mssql
                networks:
                  - devopstools-net
                labels:
            {labels}

            networks:
              devopstools-net:
                external: true
            """;

        var conn = new ServiceConnectionInfoDto(
            serviceId,
            template.Id,
            template.Name,
            instanceName,
            ConnectionStrings:
            [
                new(".NET / SqlClient (External)", $"Server={host},{port};Database={db};User Id=sa;Password={pass};TrustServerCertificate=True;", IsSecret: true),
                new(".NET / SqlClient (Internal)", $"Server={instanceName},1433;Database={db};User Id=sa;Password={pass};TrustServerCertificate=True;", IsSecret: true)
            ],
            Credentials:
            [
                new("Host", host),
                new("Port", port.ToString()),
                new("Internal Host", instanceName),
                new("Database", db),
                new("Username", "sa"),
                new("Password", pass, IsSecret: true)
            ],
            Urls: []);

        return new GeneratedServiceDeployment(yaml, conn);
    }

    private static string GenerateRandomPassword(int length)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        var result = new char[length];
        for (var i = 0; i < length; i++)
        {
            result[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }
        return new string(result);
    }

    public static string GenerateComplexPassword(int length = 16)
    {
        const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string lower = "abcdefghijklmnopqrstuvwxyz";
        const string digits = "0123456789";
        const string special = "!@#%^&*_-";
        const string all = upper + lower + digits + special;

        var finalLength = Math.Max(length, 12);
        var chars = new char[finalLength];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = special[RandomNumberGenerator.GetInt32(special.Length)];

        for (var i = 4; i < finalLength; i++)
        {
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        // Fisher-Yates shuffle
        for (var i = finalLength - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    private static string BuildLabelsBlock(string serviceType, string instanceName) =>
        $"""
                  sindri.managed: "true"
                  sindri.service: {YamlQuote(serviceType)}
                  sindri.instance: {YamlQuote(instanceName)}
            """;

    private static int ParsePort(Dictionary<string, string> p, string key, int defaultPort)
    {
        if (!p.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw))
        {
            return defaultPort;
        }

        if (!int.TryParse(raw.Trim(), out var port) || port < 1 || port > 65535)
        {
            throw new ArgumentException($"Invalid port for '{key}'. Must be between 1 and 65535.");
        }

        return port;
    }

    private static string GetRequired(Dictionary<string, string> p, string key, string? fallback = null)
    {
        if (p.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            return value.Trim();
        }

        if (!string.IsNullOrEmpty(fallback))
        {
            return fallback;
        }

        throw new ArgumentException($"Parameter '{key}' is required.");
    }

    private static string YamlQuote(string value) =>
        $"'{value.Replace("'", "''")}'";

    private static string YamlDoubleQuote(string value) =>
        $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}
