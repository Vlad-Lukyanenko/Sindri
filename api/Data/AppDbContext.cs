using Microsoft.EntityFrameworkCore;

namespace DevOpsTools.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Server> Servers => Set<Server>();
    public DbSet<DeployedService> DeployedServices => Set<DeployedService>();
    public DbSet<WebApp> WebApps => Set<WebApp>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Server>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Name).IsRequired().HasMaxLength(120);
            entity.Property(s => s.Host).IsRequired().HasMaxLength(255);
            entity.Property(s => s.Port).HasDefaultValue(22);
            entity.Property(s => s.Username).IsRequired().HasMaxLength(120);
            entity.Property(s => s.EncryptedPrivateKey).IsRequired();
            entity.Property(s => s.DockerInstalled).HasDefaultValue(false);
            entity.Property(s => s.CaddyEnabled).HasDefaultValue(false);
            entity.Property(s => s.OsInfo).HasMaxLength(255);
            entity.Property(s => s.CreatedAt).IsRequired();
        });

        modelBuilder.Entity<DeployedService>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.Property(d => d.ServiceType).IsRequired().HasMaxLength(64);
            entity.Property(d => d.InstanceName).IsRequired().HasMaxLength(64);
            entity.Property(d => d.InstallPath).IsRequired().HasMaxLength(255);
            entity.Property(d => d.EncryptedConnectionInfo).IsRequired();
            entity.Property(d => d.CreatedAt).IsRequired();

            entity.HasIndex(d => new { d.ServerId, d.InstanceName }).IsUnique();

            entity.HasOne(d => d.Server)
                .WithMany()
                .HasForeignKey(d => d.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebApp>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Name).IsRequired().HasMaxLength(64);
            entity.Property(a => a.RepoUrl).IsRequired().HasMaxLength(500);
            entity.Property(a => a.Branch).IsRequired().HasMaxLength(120).HasDefaultValue("main");
            entity.Property(a => a.DockerfilePath).IsRequired().HasMaxLength(255).HasDefaultValue("Dockerfile");
            entity.Property(a => a.InternalPort).HasDefaultValue(8080);
            entity.Property(a => a.Domain).HasMaxLength(255);
            entity.Property(a => a.LastDeployStatus).IsRequired().HasMaxLength(32).HasDefaultValue("Pending");
            entity.Property(a => a.CreatedAt).IsRequired();

            entity.HasIndex(a => new { a.ServerId, a.Name }).IsUnique();

            entity.HasOne(a => a.Server)
                .WithMany()
                .HasForeignKey(a => a.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
