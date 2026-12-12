using Microsoft.EntityFrameworkCore;
using Sindri.Core.Entities;
using Sindri.Core.Enums;

namespace Sindri.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Server> Servers => Set<Server>();
    public DbSet<DeployedService> DeployedServices => Set<DeployedService>();
    public DbSet<WebApp> WebApps => Set<WebApp>();
    public DbSet<AppUpdateStatus> AppUpdateStatuses => Set<AppUpdateStatus>();
    public DbSet<DeploymentRecord> DeploymentRecords => Set<DeploymentRecord>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuthToken> AuthTokens => Set<AuthToken>();
    public DbSet<AlertSettings> AlertSettings => Set<AlertSettings>();
    public DbSet<ActiveIncident> ActiveIncidents => Set<ActiveIncident>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SystemSettings> SystemSettings => Set<SystemSettings>();
    public DbSet<InviteLink> InviteLinks => Set<InviteLink>();
    public DbSet<BackupDestination> BackupDestinations => Set<BackupDestination>();
    public DbSet<AppBackupPolicy> AppBackupPolicies => Set<AppBackupPolicy>();
    public DbSet<BackupSnapshot> BackupSnapshots => Set<BackupSnapshot>();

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
            entity.Property(s => s.IsMonitoringEnabled).HasDefaultValue(false);
            entity.Property(s => s.AutoMetricsEnabled).HasDefaultValue(true);
            entity.Property(s => s.OsInfo).HasMaxLength(255);
            entity.Property(s => s.PanelDomain).HasMaxLength(255);
            entity.Property(s => s.PanelRepoUrl).HasMaxLength(500);
            entity.Property(s => s.PanelBranch).HasMaxLength(120);
            entity.Property(s => s.SortOrder).HasDefaultValue(0);
            entity.Property(s => s.CreatedAt).IsRequired();

            entity.HasIndex(s => new { s.OwnerUserId, s.SortOrder });

            entity.HasOne(s => s.OwnerUser)
                .WithMany()
                .HasForeignKey(s => s.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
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
            entity.Property(a => a.SourceType).IsRequired().HasMaxLength(16).HasDefaultValue("Git");
            entity.Property(a => a.TemplateId).HasMaxLength(64);
            entity.Property(a => a.DockerImage).HasMaxLength(255);
            entity.Property(a => a.RepoUrl).IsRequired().HasMaxLength(500);
            entity.Property(a => a.Branch).IsRequired().HasMaxLength(120).HasDefaultValue("main");
            entity.Property(a => a.DockerfilePath).IsRequired().HasMaxLength(255).HasDefaultValue("Dockerfile");
            entity.Property(a => a.DeploymentMode).HasConversion<string>().HasDefaultValue(AppDeploymentMode.Dockerfile);
            entity.Property(a => a.InternalPort).HasDefaultValue(8080);
            entity.Property(a => a.Domain).HasMaxLength(255);
            entity.Property(a => a.LastDeployStatus).IsRequired().HasMaxLength(32).HasDefaultValue("Pending");
            entity.Property(a => a.LastKnownStatus).HasMaxLength(32);
            entity.Property(a => a.StatusUpdatedAt).HasConversion(
                value => value,
                value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null);
            entity.Property(a => a.CurrentCommitHash).HasMaxLength(64);
            entity.Property(a => a.PreviousCommitHash).HasMaxLength(64);
            entity.Property(a => a.CreatedAt).IsRequired();

            entity.HasIndex(a => new { a.ServerId, a.Name }).IsUnique();

            entity.HasOne(a => a.Server)
                .WithMany()
                .HasForeignKey(a => a.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppUpdateStatus>(entity =>
        {
            entity.Property(a => a.AppName).HasMaxLength(64);
            entity.Property(a => a.LastCheckedAtUtc).HasConversion(
                value => value,
                value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null);
            entity.HasIndex(a => new { a.ServerId, a.AppName }).IsUnique();
            entity.HasOne<Server>()
                .WithMany()
                .HasForeignKey(a => a.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeploymentRecord>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.Property(d => d.AppName).HasMaxLength(64);
            entity.Property(d => d.SourceType).IsRequired().HasMaxLength(16).HasDefaultValue("Git");
            entity.Property(d => d.CatalogImage).HasMaxLength(255);
            entity.Property(d => d.Status).IsRequired().HasMaxLength(32).HasDefaultValue("InProgress");
            entity.Property(d => d.CommitHash).HasMaxLength(64);
            entity.Property(d => d.CommitMessage).HasMaxLength(500);
            entity.Property(d => d.Branch).HasMaxLength(120);
            entity.Property(d => d.Logs).IsRequired().HasDefaultValue(string.Empty);
            entity.Property(d => d.StartedAt).IsRequired();

            entity.HasIndex(d => new { d.WebAppId, d.StartedAt });
            entity.HasIndex(d => d.StartedAt);

            entity.HasOne(d => d.WebApp)
                .WithMany()
                .HasForeignKey(d => d.WebAppId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Server)
                .WithMany()
                .HasForeignKey(d => d.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.Property(u => u.Email).IsRequired().HasMaxLength(255);
            entity.Property(u => u.PasswordHash);
            entity.Property(u => u.IsEmailConfirmed).HasDefaultValue(false);
            entity.Property(u => u.Role).IsRequired().HasMaxLength(16).HasDefaultValue(UserRoles.User);
            entity.Property(u => u.GoogleSub).HasMaxLength(255);
            entity.Property(u => u.AvatarUrl).HasMaxLength(1000);
            entity.Property(u => u.Theme).IsRequired().HasMaxLength(32).HasDefaultValue("midnight");
            entity.Property(u => u.CreatedAt).IsRequired();
            entity.Property(u => u.DisplayName).HasMaxLength(200);
            entity.Property(u => u.AuthProvider).IsRequired().HasMaxLength(16).HasDefaultValue(AuthProviders.Local);
            entity.Property(u => u.IsActive).HasDefaultValue(true);
            entity.Property(u => u.IsTwoFactorEnabled).HasDefaultValue(false);
            entity.Property(u => u.TwoFactorSecretEncrypted);
            entity.Property(u => u.TwoFactorPendingSecretEncrypted);
            entity.Property(u => u.RecoveryCodesHashesJson);
            entity.Property(u => u.LastUsedTotpTimeStep);

            entity.HasOne(u => u.InvitedByInvite)
                .WithMany()
                .HasForeignKey(u => u.InvitedByInviteId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(u => u.Email).IsUnique();
            entity.HasIndex(u => u.GoogleSub)
                .IsUnique()
                .HasFilter("\"GoogleSub\" IS NOT NULL AND \"GoogleSub\" != ''");
        });

        modelBuilder.Entity<AuthToken>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.TokenHash).IsRequired().HasMaxLength(128);
            entity.Property(t => t.Type).IsRequired().HasMaxLength(64);
            entity.Property(t => t.ExpiresAt).IsRequired();

            entity.HasIndex(t => t.TokenHash);
            entity.HasIndex(t => new { t.UserId, t.Type });

            entity.HasOne(t => t.User)
                .WithMany()
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AlertSettings>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Id).ValueGeneratedOnAdd();
            entity.Property(a => a.IsEnabled).HasDefaultValue(false);
            entity.Property(a => a.TelegramBotToken).HasMaxLength(1000);
            entity.Property(a => a.TelegramChatId).HasMaxLength(120);
            entity.Property(a => a.DeadManSwitchUrl).HasMaxLength(500);
            entity.Property(a => a.CheckIntervalSeconds).HasDefaultValue(60);
            entity.Property(a => a.DiskThresholdPercent).HasDefaultValue(85);
            entity.Property(a => a.CpuThresholdPercent).HasDefaultValue(90);
            entity.Property(a => a.RamThresholdPercent).HasDefaultValue(90);
            entity.Property(a => a.SustainedMinutes).HasDefaultValue(5);

            entity.HasIndex(a => a.OwnerUserId).IsUnique();

            entity.HasOne(a => a.OwnerUser)
                .WithMany()
                .HasForeignKey(a => a.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ActiveIncident>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.Property(i => i.IncidentKey).IsRequired().HasMaxLength(160);
            entity.Property(i => i.Summary).IsRequired().HasMaxLength(500);
            entity.Property(i => i.FiredAtUtc).IsRequired();

            entity.HasIndex(i => new { i.ServerId, i.IncidentKey, i.ResolvedAtUtc });
            entity.HasIndex(i => i.FiredAtUtc);

            entity.HasOne(i => i.Server)
                .WithMany()
                .HasForeignKey(i => i.ServerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SystemSettings>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.GoogleAuthEnabled).HasDefaultValue(false);
            entity.Property(s => s.GoogleClientId).HasMaxLength(500);
            entity.Property(s => s.GoogleClientSecret);
            entity.Property(s => s.AdminEmails).HasMaxLength(2000);
            entity.Property(s => s.RegistrationMode).HasMaxLength(32);
            entity.Property(s => s.EnforceTwoFactor).HasDefaultValue(false);
        });

        modelBuilder.Entity<InviteLink>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Token).IsRequired().HasMaxLength(128);
            entity.Property(i => i.Note).HasMaxLength(200);
            // Optimistic concurrency: two simultaneous registrations on a single-use link
            // cannot both succeed, the second SaveChanges fails.
            entity.Property(i => i.UsedCount).HasDefaultValue(0).IsConcurrencyToken();
            entity.HasIndex(i => i.Token).IsUnique();
            entity.HasIndex(i => i.CreatedAt);
        });

        modelBuilder.Entity<BackupDestination>(entity =>
        {
            entity.HasKey(d => d.Id);
            entity.Property(d => d.Name).IsRequired().HasMaxLength(120);
            entity.Property(d => d.ProviderType).IsRequired().HasMaxLength(32);
            entity.Property(d => d.EncryptedCredentialsJson).IsRequired();
            entity.Property(d => d.BasePath).HasMaxLength(1000);
            entity.Property(d => d.LastTestStatus).IsRequired().HasMaxLength(32).HasDefaultValue("NotTested");
            entity.Property(d => d.CreatedAt).IsRequired();
            entity.Property(d => d.LastTestedAt).HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null);

            entity.HasIndex(d => d.OwnerUserId);
            entity.HasIndex(d => new { d.OwnerUserId, d.Name }).IsUnique();

            entity.HasOne(d => d.OwnerUser)
                .WithMany()
                .HasForeignKey(d => d.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AppBackupPolicy>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.CronExpression).IsRequired().HasMaxLength(100).HasDefaultValue("0 2 * * *");
            entity.Property(p => p.DestinationIdsJson).IsRequired().HasDefaultValue("[]");
            entity.Property(p => p.RetentionCount).HasDefaultValue(7);
            entity.Property(p => p.Enabled).HasDefaultValue(false);
            entity.Property(p => p.IncludeDatabaseDump).HasDefaultValue(true);
            entity.Property(p => p.IncludeVolumes).HasDefaultValue(true);

            entity.HasIndex(p => p.AppId).IsUnique();

            entity.HasOne(p => p.App)
                .WithMany()
                .HasForeignKey(p => p.AppId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupSnapshot>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.TriggerType).IsRequired().HasMaxLength(16);
            entity.Property(s => s.Status).IsRequired().HasMaxLength(16);
            entity.Property(s => s.ArtifactPath).IsRequired().HasMaxLength(4000);
            entity.Property(s => s.ErrorMessage).HasMaxLength(4000);
            entity.Property(s => s.SizeBytes);
            entity.Property(s => s.StartedAt).IsRequired();
            entity.Property(s => s.FinishedAt).HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : null);

            entity.HasIndex(s => new { s.AppId, s.StartedAt });
            entity.HasIndex(s => new { s.DestinationId, s.StartedAt });
            entity.HasIndex(s => new { s.Status, s.StartedAt });

            entity.HasOne(s => s.App)
                .WithMany()
                .HasForeignKey(s => s.AppId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.Destination)
                .WithMany()
                .HasForeignKey(s => s.DestinationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Category).IsRequired().HasMaxLength(32);
            entity.Property(a => a.Action).IsRequired().HasMaxLength(64);
            entity.Property(a => a.TargetType).IsRequired().HasMaxLength(64);
            entity.Property(a => a.TargetId).HasMaxLength(128);
            entity.Property(a => a.TargetName).HasMaxLength(255);
            entity.Property(a => a.UserEmail).HasMaxLength(255);
            entity.Property(a => a.Details).HasMaxLength(2000);
            entity.Property(a => a.IpAddress).HasMaxLength(64);
            entity.Property(a => a.Status).IsRequired().HasMaxLength(16);
            entity.Property(a => a.CreatedAt).IsRequired();

            entity.HasIndex(a => new { a.OwnerUserId, a.CreatedAt });
            entity.HasIndex(a => a.CreatedAt);
            entity.HasIndex(a => a.Category);
            entity.HasIndex(a => a.Status);

            entity.HasOne(a => a.OwnerUser)
                .WithMany()
                .HasForeignKey(a => a.OwnerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
