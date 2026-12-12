namespace Sindri.Application.Features.Audit;

/// <summary>Stable category values stored on <see cref="Data.AuditLog.Category"/>.</summary>
public static class AuditCategories
{
    public const string Auth = "Auth";
    public const string App = "App";
    public const string Config = "Config";
    public const string Firewall = "Firewall";
    public const string Server = "Server";
}

/// <summary>Stable target-type values stored on <see cref="Data.AuditLog.TargetType"/>.</summary>
public static class AuditTargetTypes
{
    public const string User = "User";
    public const string Application = "Application";
    public const string Service = "Service";
    public const string Container = "Container";
    public const string Firewall = "Firewall";
    public const string FirewallRule = "FirewallRule";
    public const string Server = "Server";
    public const string BackupDestination = "BackupDestination";
    public const string BackupSnapshot = "BackupSnapshot";
    public const string Blueprint = "Blueprint";
}

/// <summary>
/// Central catalogue of audit action verbs. Keeping these in one place avoids
/// spelling drift across the many controllers that emit audit events.
/// </summary>
public static class AuditActions
{
    // Authentication
    public const string AuthInitialSetup = "auth.initial_setup";
    public const string AuthLogin = "auth.login";
    public const string AuthGoogleLogin = "auth.google_login";
    public const string AuthGoogleLink = "auth.google_link";
    public const string AuthGoogleRegister = "auth.google_register";
    public const string AuthTwoFactorEnabled = "auth.2fa.enabled";
    public const string AuthTwoFactorDisabled = "auth.2fa.disabled";
    public const string AuthTwoFactorRecoveryRegenerated = "auth.2fa.recovery_regenerated";
    public const string AuthTwoFactorLogin = "auth.2fa.login";
    public const string AuthTwoFactorRecoveryLogin = "auth.2fa.recovery_login";
    public const string AuthTwoFactorFailed = "auth.2fa.failed";
    public const string AuthTwoFactorCliReset = "auth.2fa.cli_reset";

    // Applications
    public const string AppCreate = "app.create";
    public const string AppInstall = "app.install";
    public const string AppDeploy = "app.deploy";
    public const string AppUpdate = "app.update";
    public const string AppConfigSave = "app.config.save";
    public const string AppConfigApply = "app.config.apply";
    public const string AppEnvUpdate = "app.env_update";
    public const string AppStart = "app.start";
    public const string AppStop = "app.stop";
    public const string AppRestart = "app.restart";
    public const string AppDelete = "app.delete";
    public const string AppUninstall = "app.uninstall";

    // Raw containers
    public const string ContainerStart = "container.start";
    public const string ContainerStop = "container.stop";
    public const string ContainerRestart = "container.restart";
    public const string ContainerRemove = "container.remove";
    public const string ContainerShell = "container.shell";

    // Deployed services
    public const string ServiceConfigApply = "service.config.apply";
    public const string ServiceDelete = "service.delete";

    // Firewall (UFW)
    public const string FirewallEnable = "firewall.enable";
    public const string FirewallRuleAdd = "firewall.rule_add";
    public const string FirewallRuleDelete = "firewall.rule_delete";

    // System settings
    public const string SystemSettingsUpdated = "system.settings.updated";

    // Servers
    public const string ServerCreate = "server.create";
    public const string ServerUpdate = "server.update";
    public const string ServerDelete = "server.delete";
    public const string PanelRedeploy = "server.panel.redeploy";
    public const string ServerInit = "server.init";
    public const string ServerHardeningSwap = "server.hardening.swap";
    public const string ServerHardeningSshPassword = "server.hardening.ssh-disable-password";
    public const string ServerHardeningFail2ban = "server.hardening.fail2ban";

    // SSH keys (never log key material or passwords)
    public const string SshKeyBootstrapped = "SshKeyBootstrapped";
    public const string SshKeyGenerated = "SshKeyGenerated";
    public const string SshPrivateKeyViewed = "SshPrivateKeyViewed";

    // Backup destinations
    public const string BackupDestinationCreated = "backup.destination.created";
    public const string BackupDestinationUpdated = "backup.destination.updated";
    public const string BackupDestinationDeleted = "backup.destination.deleted";
    public const string BackupDestinationTested = "backup.destination.tested";
    public const string BackupDestinationGoogleLinked = "backup.destination.google_linked";

    // Blueprint (infrastructure snapshot)
    public const string BlueprintExported = "backup.blueprint.exported";
    public const string BlueprintImported = "backup.blueprint.imported";
    public const string FullBackupRun = "backup.full.run";

    // App backups
    public const string BackupPolicySaved = "backup.policy.saved";
    public const string BackupRun = "backup.run";
    public const string BackupDeleted = "backup.deleted";
    public const string BackupRestored = "backup.restored";
}
