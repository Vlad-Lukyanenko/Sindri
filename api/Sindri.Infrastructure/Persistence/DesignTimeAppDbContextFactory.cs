using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Sindri.Infrastructure.Persistence;

/// <summary>
/// Design-time factory used by <c>dotnet ef migrations add</c> so migrations can be
/// generated without a live PostgreSQL instance. The connection string matches the
/// local-development fallback and is never used to open a connection during scaffolding.
/// </summary>
public sealed class DesignTimeAppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(
                "Host=localhost;Port=5432;Database=sindri;Username=sindri;Password=sindri",
                npgsql => npgsql.MigrationsAssembly("Sindri.Infrastructure"))
            .Options;

        return new AppDbContext(options);
    }
}
