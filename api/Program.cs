using DevOpsTools.Api.Data;
using DevOpsTools.Api.Features.Containers;
using DevOpsTools.Api.Features.Servers;
using DevOpsTools.Api.Hubs;
using DevOpsTools.Api.Infrastructure.Security;
using DevOpsTools.Api.Infrastructure.Ssh;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var dataDir = Path.Combine(
    builder.Environment.ContentRootPath,
    builder.Configuration["Storage:DataDirectory"] ?? "data");
var keysDir = Path.Combine(dataDir, "keys");
Directory.CreateDirectory(dataDir);
Directory.CreateDirectory(keysDir);

var dbPath = Path.Combine(dataDir, "devopstools.db");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysDir))
    .SetApplicationName("DevOpsTools");

builder.Services.AddSingleton<SecretProtector>();
builder.Services.AddSingleton<SshClientService>();
builder.Services.AddSingleton<DockerCommandService>();
builder.Services.AddScoped<ServerSyncService>();
builder.Services.AddControllers();
builder.Services.AddSignalR();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    // Baseline pre-existing EnsureCreated() SQLite DBs once so MigrateAsync() succeeds without data loss
    var firstMigration = db.Database.GetMigrations().FirstOrDefault();
    if (firstMigration is not null)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }

        static async Task<bool> TableExistsAsync(System.Data.Common.DbConnection c, string tableName)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            var p = cmd.CreateParameter();
            p.ParameterName = "$name";
            p.Value = tableName;
            cmd.Parameters.Add(p);
            return await cmd.ExecuteScalarAsync() is not null;
        }

        var hasServers = await TableExistsAsync(conn, "Servers");
        var hasHistory = await TableExistsAsync(conn, "__EFMigrationsHistory");
        if (hasServers && !hasHistory)
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
                    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
                    "ProductVersion" TEXT NOT NULL
                );
                """);
            await db.Database.ExecuteSqlRawAsync(
                """INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ({0}, {1});""",
                firstMigration,
                "10.0.0");
        }
    }

    await db.Database.MigrateAsync();
}

app.UseCors();
app.MapControllers();
app.MapHub<TerminalHub>("/hubs/terminal");
app.MapHub<SshShellHub>("/hubs/shell");

app.Run();
