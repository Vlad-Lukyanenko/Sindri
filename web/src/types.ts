import type { ThemeId } from "./themes/themes";

export type AuditCategory = "Auth" | "App" | "Config" | "Firewall" | "Server";
export type AuditStatus = "Success" | "Failed";
export type UserRole = "Admin" | "User";

export interface AuditLogEntry {
  id: string;
  createdAt: string;
  userId: string | null;
  userEmail: string | null;
  category: string;
  action: string;
  targetType: string;
  targetId: string | null;
  targetName: string | null;
  details: string | null;
  ipAddress: string | null;
  status: string;
}

export interface AuditLogPage {
  items: AuditLogEntry[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

export interface AuditLogQuery {
  category?: string;
  status?: string;
  search?: string;
  from?: string;
  to?: string;
  page?: number;
  pageSize?: number;
}

export interface AuthConfig {
  googleEnabled: boolean;
  googleClientId: string | null;
}

export interface AuthSession {
  email: string;
  role: UserRole;
  avatarUrl?: string | null;
  theme?: ThemeId | null;
  remainingRecoveryCodes?: number;
  lowRecoveryCodesWarning?: boolean;
}

export interface TwoFactorChallengeResponse {
  requiresTwoFactor: true;
  challengeToken: string;
}

export type AuthLoginResult = AuthSession | TwoFactorChallengeResponse;

export function isTwoFactorChallenge(
  result: AuthLoginResult
): result is TwoFactorChallengeResponse {
  return "requiresTwoFactor" in result && result.requiresTwoFactor === true;
}

export interface AuthMe {
  id: string;
  email: string;
  role: UserRole;
  avatarUrl?: string | null;
  theme: ThemeId;
  hasPassword: boolean;
  googleLinked: boolean;
  isTwoFactorEnabled: boolean;
  remainingRecoveryCodes: number;
  enforceTwoFactor: boolean;
}

export interface TwoFactorSetupResponse {
  secret: string;
  otpauthUri: string;
}

export interface TwoFactorRecoveryCodesResponse {
  recoveryCodes: string[];
}

export interface TwoFactorVerifyLoginResponse extends AuthSession {
  remainingRecoveryCodes: number;
  lowRecoveryCodesWarning: boolean;
}

export interface AuthStatus {
  isAuthenticated: boolean;
  email: string | null;
  role?: UserRole | null;
  avatarUrl?: string | null;
  registrationAllowed: boolean;
  registrationMode: RegistrationMode;
  hasUsers: boolean;
  theme?: ThemeId | null;
  isTwoFactorEnabled?: boolean;
  enforceTwoFactor?: boolean;
}

export interface UserPreferences {
  theme: ThemeId;
}

export type RegistrationMode = "Disabled" | "InviteOnly" | "Public";

export interface InviteLink {
  id: string;
  token: string;
  note: string | null;
  maxUses: number | null;
  usedCount: number;
  status: "Active" | "Used" | "Expired" | "Revoked";
  expiresAt: string | null;
  revokedAt: string | null;
  createdAt: string;
}

export interface AdminUser {
  id: string;
  email: string;
  displayName: string | null;
  role: UserRole;
  authProvider: "Local" | "Google";
  isActive: boolean;
  inviteNote: string | null;
  invitedByLink: boolean;
  createdAt: string;
  lastLoginAt: string | null;
  serversCount: number;
  appsCount: number;
}

export interface CreateInviteRequest {
  note?: string;
  maxUses?: number;
  expiresInHours?: number;
}

export interface InviteValidation {
  valid: boolean;
  reason?: string;
}

export interface SystemSettings {
  allowRegistration: boolean;
  registrationMode: RegistrationMode;
  googleAuthEnabled: boolean;
  googleClientId: string | null;
  adminEmails: string | null;
  googleClientIdFromEnv: boolean;
  adminEmailsFromEnv: boolean;
  hasGoogleClientSecret: boolean;
  googleClientSecretFromEnv: boolean;
  enforceTwoFactor?: boolean;
}

export interface UpdateSystemSettingsRequest {
  allowRegistration?: boolean;
  registrationMode?: RegistrationMode;
  googleAuthEnabled: boolean;
  googleClientId: string | null;
  adminEmails: string | null;
  googleClientSecret?: string | null;
  clearGoogleClientSecret?: boolean;
  enforceTwoFactor?: boolean;
}

export interface DnsVerificationResult {
  domain: string;
  expectedIp: string | null;
  resolvedIps: string[];
  status: "Matched" | "Mismatch" | "NotFound" | "Error";
  isMatch: boolean;
  message: string;
}

export type OsCompatibility = "Supported" | "Untested" | "Unsupported";

export interface PanelSource {
  isOfficialRepo: boolean;
  officialRepoUrl: string;
  customRepoUrl: string | null;
  branch: string;
  currentCommitHash: string | null;
}

export interface Server extends PanelSource {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  hasPassphrase: boolean;
  dockerInstalled: boolean;
  caddyEnabled: boolean;
  isMonitoringEnabled: boolean;
  osInfo: string | null;
  osShort?: string | null;
  isPanelHost?: boolean;
  dockerStatus?: "Running" | "Stopped" | "NotInstalled" | "Unknown";
  architecture?: string | null;
  osCompatibility?: OsCompatibility | null;
  panelDomain?: string | null;
  sortOrder: number;
  createdAt: string;
}

export interface CreateServerRequest {
  name: string;
  host: string;
  port: number;
  username: string;
  privateKey: string;
  passphrase?: string;
  isMonitoringEnabled?: boolean;
}

export interface BootstrapSshKeyRequest {
  name: string;
  host: string;
  port: number;
  username: string;
  temporaryPassword: string;
  isMonitoringEnabled?: boolean;
}

export interface BootstrapSshKeyResponse {
  server: Server;
  keyType: string;
  fingerprint: string;
  publicKey: string;
  privateKey: string;
}

export interface GeneratedSshKey {
  keyType: string;
  fingerprint: string;
  publicKey: string;
  privateKey: string;
}

export interface ServerSshKey {
  keyType: string;
  fingerprint: string;
  publicKey: string;
  privateKey: string | null;
}

export interface UpdateServerRequest {
  name: string;
  host: string;
  port: number;
  username: string;
  privateKey?: string;
  passphrase?: string;
  clearPassphrase?: boolean;
  isMonitoringEnabled?: boolean;
}

export interface AlertSettings {
  isEnabled: boolean;
  hasTelegramBotToken: boolean;
  telegramBotTokenMasked: string | null;
  telegramChatId: string | null;
  deadManSwitchUrl: string | null;
  checkIntervalSeconds: number;
  diskThresholdPercent: number;
  cpuThresholdPercent: number;
  ramThresholdPercent: number;
  sustainedMinutes: number;
}

export interface UpdateAlertSettingsRequest {
  isEnabled: boolean;
  telegramBotToken?: string | null;
  clearTelegramBotToken?: boolean;
  telegramChatId?: string | null;
  deadManSwitchUrl?: string | null;
  checkIntervalSeconds: number;
  diskThresholdPercent: number;
  cpuThresholdPercent: number;
  ramThresholdPercent: number;
  sustainedMinutes: number;
}

export interface SendTestAlertRequest {
  telegramBotToken?: string | null;
  telegramChatId?: string | null;
}

export interface SendTestAlertResponse {
  success: boolean;
  message: string;
}

export interface ActiveIncident {
  id: string;
  serverId: string;
  serverName: string;
  incidentKey: string;
  summary: string;
  firedAtUtc: string;
  resolvedAtUtc: string | null;
  isActive: boolean;
}

export interface TestConnectionResponse {
  success: boolean;
  message: string;
  osInfo: string | null;
  architecture?: string | null;
  osCompatibility?: OsCompatibility | null;
  dockerInstalled: boolean;
  caddyEnabled: boolean;
  importedServicesCount?: number;
  importedAppsCount?: number;
}

export type ServerInitStep = "docker" | "swap" | "ufw" | "caddy";

export interface ServerInitEvent {
  step: ServerInitStep | "result";
  state: "pending" | "running" | "completed" | "skipped" | "failed";
  message: string;
}

export interface ServerSyncResult {
  importedServicesCount: number;
  importedAppsCount: number;
}

export interface ServerMetrics {
  cpuPercent: number;
  cpuCores: number;
  loadAverage: string;
  ramUsedBytes: number;
  ramTotalBytes: number;
  ramPercent: number;
  diskUsedBytes: number;
  diskTotalBytes: number;
  diskAvailableBytes?: number | null;
  diskPercent: number;
  uptimeSeconds: number;
  collectedAt: string;
}

export interface ServerMetricsResponse {
  metrics: ServerMetrics | null;
  autoMetricsEnabled: boolean;
  metricsUpdatedAt: string | null;
}

export interface DockerPruneResult {
  reclaimedBytes: number;
  details: string;
}

export interface SelfHostPanelRequest {
  domain: string;
}

export interface SelfHostPanelResponse extends PanelSource {
  success: boolean;
  action: "deployed" | "updated" | string;
  domain: string;
  url: string;
  message: string;
  logs: string;
  caddyEnabled: boolean;
  selfRestarting?: boolean;
}

export type HardeningCheckStatus = "ok" | "warning";

export interface SwapAuditItem {
  status: HardeningCheckStatus;
  details: string;
  canAutoFix: boolean;
  swapTotalBytes: number;
  diskAvailableBytes: number;
  blockedReason?: string | null;
}

export interface SshPasswordAuthAuditItem {
  status: HardeningCheckStatus;
  details: string;
  canAutoFix: boolean;
  hasAuthorizedKeys: boolean;
  usesSshKey: boolean;
  blockedReason?: string | null;
}

export interface UfwAuditItem {
  status: HardeningCheckStatus;
  details: string;
  canAutoFix: boolean;
  installed: boolean;
  sshPort: number;
  rules: string[];
}

export interface Fail2banAuditItem {
  status: HardeningCheckStatus;
  details: string;
  canAutoFix: boolean;
}

export interface ServerHardeningAudit {
  swap: SwapAuditItem;
  sshPasswordAuth: SshPasswordAuthAuditItem;
  ufw: UfwAuditItem;
  fail2ban: Fail2banAuditItem;
  warningsCount: number;
  checkedAt: string;
}

export interface HardeningActionResult {
  success: boolean;
  message: string;
  output: string;
  audit: ServerHardeningAudit;
}

export interface ContainerItem {
  id: string;
  names: string;
  image: string;
  state: string;
  status: string;
  ports: string;
  createdAt: string;
  isProtected?: boolean;
  composeProject?: string | null;
  composeService?: string | null;
  appName?: string | null;
  appRole?: string | null;
}

export type ContainerAction = "start" | "stop" | "restart" | "remove";

export interface CatalogField {
  name: string;
  label: string;
  type: "text" | "number" | "password";
  defaultValue: string;
  required: boolean;
  autoGeneratePassword: boolean;
  placeholder?: string | null;
}

export interface CatalogResources {
  minCpuCores: number;
  minRamMb: number;
  minDiskGb: number;
  containerCount: number;
  architectures: string[];
}

export interface CatalogService extends CatalogResources {
  id: string;
  name: string;
  category: string;
  group: string;
  sortOrder: number;
  image: string;
  description: string;
  defaultInstanceName: string;
  defaultPorts: number[];
  fields: CatalogField[];
}

export interface DeployedService {
  id: string;
  serverId: string;
  serviceType: string;
  serviceName: string;
  instanceName: string;
  installPath: string;
  createdAt: string;
}

export interface ServiceConfig {
  envVars: string;
  composeContent: string;
}

export interface UpdateServiceConfigRequest {
  envVars?: string;
  composeContent?: string;
}

export interface ConnectionEntry {
  label: string;
  value: string;
  isSecret: boolean;
  isUrl: boolean;
}

export interface ServiceConnectionInfo {
  serviceId: string;
  serviceType: string;
  serviceName: string;
  instanceName: string;
  connectionStrings: ConnectionEntry[];
  credentials: ConnectionEntry[];
  urls: ConnectionEntry[];
}

export interface ServiceLinkPresetOption {
  id: string;
  label: string;
  envLines: string;
}

export interface ServiceLinkPreset {
  serviceId: string;
  serviceType: string;
  serviceName: string;
  instanceName: string;
  supportsCustomDatabase: boolean;
  autoCreatesDatabase: boolean;
  supportsRedisDbIndex: boolean;
  defaultDatabaseName: string | null;
  presets: ServiceLinkPresetOption[];
}

export interface LinkServiceRequest {
  presetId?: string;
  databaseName?: string;
  redisDbIndex?: number;
  createDatabase?: boolean;
}

export interface LinkServiceResponse {
  envLines: string;
  databaseCreated: boolean;
  message?: string | null;
}

export interface AppExtraPort {
  hostPort: number;
  internalPort: number;
  protocol: "tcp" | "udp" | string;
}

export interface CatalogAppPort {
  name: string;
  label: string;
  internalPort: number;
  defaultHostPort: number;
  protocol: "tcp" | "udp" | string;
  envVarName?: string | null;
  openInUfw: boolean;
}

export interface CatalogAppVolume {
  hostSubPath: string;
  containerPath: string;
}

export interface CatalogAppConfigField {
  name: string;
  envVar: string;
  label: string;
  type: "text" | "email" | "number" | "password" | "select";
  defaultValue: string;
  required: boolean;
  placeholder?: string | null;
  helpText?: string | null;
  prefillServerHost: boolean;
  hashType: "none" | "wgpw" | string;
  autoGeneratePassword?: boolean;
  options?: string[] | null;
}

export interface CatalogAppTemplate extends CatalogResources {
  id: string;
  name: string;
  websiteUrl?: string | null;
  category: string;
  description: string;
  icon: string;
  dockerImage: string;
  defaultAppName: string;
  internalWebPort: number;
  defaultHostPort: number | null;
  extraPorts: CatalogAppPort[];
  capabilities: string[];
  sysctls: string[];
  volumes: CatalogAppVolume[];
  configFields: CatalogAppConfigField[];
  exposeHostWebPort: boolean;
  attachSharedNetwork: boolean;
  vpnStaticIp?: string | null;
  requireDomain?: boolean;
}

export interface AdGuardMetadata {
  setupUrl: string;
  adminUrl: string;
  vpnDnsIp: string;
  isConfigured: boolean;
  isWgEasyLinked: boolean;
  linkedWgEasyAppName?: string | null;
}

export interface AdGuardWireGuardLinkResponse {
  app: WebApp;
  message: string;
  vpnReconnectRecommended: boolean;
}

export interface StackContainerStatus {
  role: string;
  containerName: string;
  state: string;
  status: string;
}

export interface AppStackSummary {
  runningContainers: number;
  totalContainers: number;
  containers: StackContainerStatus[];
}

export interface NextcloudMetadata {
  adminUsername: string;
  healthStatus: "Healthy" | "Degraded" | "Stopped" | "Unknown" | string;
  runningContainers: number;
  totalContainers: number;
  containers: StackContainerStatus[];
}

export interface MattermostMetadata {
  siteName: string;
  inviteOnly: boolean;
  healthStatus: "Healthy" | "Degraded" | "Stopped" | "Unknown" | string;
  runningContainers: number;
  totalContainers: number;
  containers: StackContainerStatus[];
}

export interface MatrixMetadata {
  adminUsername: string;
  adminMatrixId: string;
  privateMode: boolean;
  healthStatus: "Healthy" | "Degraded" | "Stopped" | "Unknown" | string;
  runningContainers: number;
  totalContainers: number;
  containers: StackContainerStatus[];
}

export interface MatrixUser {
  name: string;
  admin: boolean;
  deactivated: boolean;
}

export interface MatrixConfig {
  searchAllUsers: boolean;
  disableFederation: boolean;
}

export type MatrixCallsStatus = "running" | "stopped" | "not_installed";

export interface MatrixUsersResponse {
  serverName: string;
  containerName: string;
  users: MatrixUser[];
  config: MatrixConfig;
  callsEnabled: boolean;
  callsStatus: MatrixCallsStatus;
}

export interface MatrixCallsStatusResponse {
  callsEnabled: boolean;
  callsStatus: MatrixCallsStatus;
  message: string;
}

export interface CreateMatrixUserRequest {
  username: string;
  password: string;
  isAdmin: boolean;
}

export interface CreateMatrixUserResponse {
  matrixId: string;
  username: string;
  serverName: string;
  isAdmin: boolean;
}

export interface InstallCatalogAppRequest {
  templateId: string;
  name: string;
  domain?: string;
  hostPort?: number | null;
  configValues: Record<string, string>;
}

export type AppDeploymentMode = "Dockerfile" | "GitCompose" | "InlineCompose";

export interface WebApp {
  id: string;
  serverId: string;
  name: string;
  sourceType: "Git" | "Catalog" | string;
  templateId: string | null;
  dockerImage: string | null;
  extraPorts: AppExtraPort[];
  repoUrl: string;
  branch: string;
  hasGitToken: boolean;
  dockerfilePath: string;
  deploymentMode: AppDeploymentMode;
  composeFilePath: string | null;
  targetServiceName: string | null;
  internalPort: number;
  containerPort?: number | null;
  domain: string | null;
  hostPort: number | null;
  hasEnvVars: boolean;
  lastDeployStatus: "Pending" | "Queued" | "Building" | "Running" | "Failed" | string;
  /** Last observed live Docker status ("Running" | "Stopped" | "Partial" | "Unknown"). */
  lastKnownStatus?: "Running" | "Stopped" | "Partial" | "Unknown" | string | null;
  /** Cached "Stack (X/Y)" snapshot from the last live Docker check. */
  stack?: AppStackSummary | null;
  statusUpdatedAt?: string | null;
  currentCommitHash: string | null;
  previousCommitHash: string | null;
  lastDeployedAt: string | null;
  createdAt: string;
  adGuard?: AdGuardMetadata | null;
  nextcloud?: NextcloudMetadata | null;
  mattermost?: MattermostMetadata | null;
  matrix?: MatrixMetadata | null;
  openClawUrl?: string | null;
  forgejoAdminUsername?: string | null;
}

export interface AppUpdateStatus {
  id: string;
  serverId: string;
  appName: string;
  imageReference: string;
  localDigest: string | null;
  remoteDigest: string | null;
  hasUpdate: boolean;
  lastCheckedAtUtc: string | null;
  lastError: string | null;
}

export interface AppImageUpdateEvent {
  step: "snapshot" | "pull" | "recreate" | "verify" | "cleanup" | "result";
  state: "running" | "completed" | "warning" | "failed";
  message: string | null;
  updateStatus: AppUpdateStatus | null;
}

export interface WebAppDetail extends Omit<WebApp, "hasEnvVars"> {
  envVars: string;
  composeContent: string | null;
}

export interface CreateWebAppRequest {
  name: string;
  repoUrl?: string;
  deploymentMode?: AppDeploymentMode;
  branch?: string;
  gitToken?: string;
  dockerfilePath?: string;
  composeFilePath?: string;
  composeContent?: string;
  targetServiceName?: string;
  internalPort: number;
  containerPort?: number | null;
  domain?: string;
  hostPort?: number | null;
  envVars?: string;
}

export interface UpdateWebAppRequest {
  repoUrl?: string;
  branch?: string;
  gitToken?: string;
  clearGitToken?: boolean;
  dockerfilePath?: string;
  composeFilePath?: string;
  composeContent?: string;
  targetServiceName?: string;
  internalPort: number;
  containerPort?: number | null;
  domain?: string;
  hostPort?: number | null;
  envVars?: string;
}

export interface DeploymentSummary {
  id: string;
  status: "Queued" | "InProgress" | "Success" | "Failed" | string;
  commitHash: string | null;
  commitMessage: string | null;
  branch: string;
  startedAt: string;
  finishedAt: string | null;
  durationSeconds: number | null;
}

export interface DeploymentDetail extends DeploymentSummary {
  webAppId: string;
  logs: string;
}

export interface OverviewAlert {
  serverId: string;
  serverName: string;
  severity: "critical" | "warning" | string;
  message: string;
}

export interface OverviewSummary {
  totalServers: number;
  onlineServers: number;
  totalApps: number;
  totalServices: number;
  avgCpuPercent: number;
  totalRamUsedGb: number;
  totalRamTotalGb: number;
  alerts: OverviewAlert[];
}

export interface OverviewServer {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  isOnline: boolean;
  isDockerInstalled: boolean;
  uptime: string | null;
  cpuPercent: number;
  ramPercent: number;
  ramUsedGb: number;
  ramTotalGb: number;
  diskPercent: number;
  diskUsedGb: number;
  diskTotalGb: number;
  appsCount: number;
  servicesCount: number;
  errorMessage?: string | null;
  /** false when served from the database cache without an SSH check. */
  statusKnown: boolean;
  hasMetrics: boolean;
  autoMetricsEnabled: boolean;
  metricsUpdatedAt: string | null;
}

export interface OverviewActivity {
  id: string;
  serverId: string;
  serverName: string;
  appId: string | null;
  appName: string;
  status: "InProgress" | "Success" | "Failed" | string;
  sourceType: "Git" | "Catalog" | "MatrixUser" | "MatrixConfig" | "MatrixCalls" | string;
  catalogImage?: string | null;
  branch: string | null;
  commitHash: string | null;
  startedAt: string;
  finishedAt: string | null;
  message?: string | null;
}

export interface OverviewResponse {
  summary: OverviewSummary;
  servers: OverviewServer[];
  recentActivity: OverviewActivity[];
  collectedAt: string;
}

export interface TerminalChunk {
  stream: "stdout" | "stderr" | "system";
  text: string;
  timestamp: string;
  isCompleted?: boolean;
  exitCode?: number | null;
  dockerInstalled?: boolean | null;
  serviceDeployed?: boolean | null;
  appDeployed?: boolean | null;
}

// ---------------------------------------------------------------------------
// Backups
// ---------------------------------------------------------------------------

export type BackupProviderType = "GoogleDrive" | "S3" | "Sftp" | "WebDav";

export interface BackupDestinationPublicConfig {
  bucket: string | null;
  region: string | null;
  endpoint: string | null;
  host: string | null;
  port: number | null;
  username: string | null;
  url: string | null;
  vendor: string | null;
  accountEmail: string | null;
}

export interface BackupDestination {
  id: string;
  name: string;
  providerType: BackupProviderType;
  basePath: string;
  createdAt: string;
  lastTestedAt: string | null;
  lastTestStatus: "NotTested" | "Success" | "Failed" | string;
  publicConfig: BackupDestinationPublicConfig;
}

export interface UpsertBackupDestinationRequest {
  name: string;
  providerType: BackupProviderType;
  basePath?: string | null;
  bucket?: string | null;
  region?: string | null;
  accessKeyId?: string | null;
  secretAccessKey?: string | null;
  endpoint?: string | null;
  host?: string | null;
  port?: number | null;
  username?: string | null;
  password?: string | null;
  privateKey?: string | null;
  passphrase?: string | null;
  knownHosts?: string | null;
  url?: string | null;
  vendor?: string | null;
  bearerToken?: string | null;
  clearSecrets?: boolean;
}

export interface BackupDestinationTestResult {
  success: boolean;
  message: string;
  testedAt: string | null;
  lastTestStatus: string;
}

export interface GoogleAuthUrl {
  authUrl: string;
  redirectUri: string;
}

export interface AppBackupPolicy {
  id: string | null;
  appId: string;
  enabled: boolean;
  cronExpression: string;
  destinationIds: string[];
  retentionCount: number;
  includeDatabaseDump: boolean;
  includeVolumes: boolean;
}

export interface UpdateAppBackupPolicyRequest {
  enabled: boolean;
  cronExpression: string;
  destinationIds: string[] | null;
  retentionCount: number;
  includeDatabaseDump: boolean;
  includeVolumes: boolean;
}

export interface BackupSnapshot {
  id: string;
  appId: string;
  destinationId: string;
  destinationName: string;
  providerType: BackupProviderType | string;
  triggerType: "Manual" | "Scheduled" | string;
  status: "Running" | "Success" | "Failed" | string;
  artifactPath: string;
  sizeBytes: number | null;
  startedAt: string;
  finishedAt: string | null;
  durationSeconds: number | null;
  errorMessage: string | null;
}

export interface BackupOperationEvent {
  step: string;
  state: string;
  message: string | null;
  destinationId?: string | null;
  destinationName?: string | null;
  snapshotId?: string | null;
  status?: string | null;
  sizeBytes?: number | null;
}

export interface StartBackupRequest {
  destinationIds?: string[] | null;
}

export interface BackupBundle {
  name: string;
}

export interface StartFullBackupRequest {
  destinationId: string;
  encryptBlueprint: boolean;
  passphrase?: string | null;
  includeDatabaseDumps: boolean;
  includeVolumes: boolean;
}

export interface StartFullBackupResult {
  jobId: string;
}

export interface FullBackupStepStatus {
  status: "Pending" | "Running" | "Done" | "Failed" | string;
  errorMessage: string | null;
}

export interface FullBackupItemStatus {
  serverId: string;
  serverName: string;
  appId: string;
  appName: string;
  status: "Pending" | "Running" | "Done" | "Failed" | string;
  sizeBytes: number | null;
  errorMessage: string | null;
}

export interface FullBackupJobStatus {
  jobId: string;
  status: "Running" | "Success" | "PartialSuccess" | "Failed" | string;
  startedAt: string;
  finishedAt: string | null;
  packagePath: string | null;
  blueprint: FullBackupStepStatus;
  items: FullBackupItemStatus[];
  errorMessage: string | null;
}

export interface BlueprintAppPreviewDto {
  key: string;
  serverName: string;
  name: string;
  status: "New" | "Exists" | string;
  existingAppId: string | null;
  conflict: string | null;
  hasAppData: boolean;
}

export interface BlueprintServerPreviewDto {
  key: string;
  name: string;
  host: string;
  status: "New" | "Exists" | string;
  existingId: string | null;
  conflict: string | null;
  apps: BlueprintAppPreviewDto[];
}

export interface BlueprintPreviewDto {
  schemaVersion: number;
  servers: BlueprintServerPreviewDto[];
  hasAppData: boolean;
}

export interface BlueprintExportResult {
  uploadedToDestination: boolean;
  destinationName: string | null;
  artifactPath: string | null;
  serverCount: number;
  appCount: number;
  warnings: string[];
}

export interface BlueprintImportResult {
  createdServers: number;
  existingServers: number;
  createdApps: number;
  skippedApps: number;
  deployedApps: number;
  warnings: string[];
  restoredApps: number;
}

export interface ExportBlueprintRequest {
  passphrase?: string | null;
  destinationId?: string | null;
}

export type TerminalSession =
  | {
      mode: "install-docker";
      serverId: string;
      title: string;
      subtitle: string;
    }
  | {
      mode: "uninstall-docker";
      serverId: string;
      wipeData: boolean;
      title: string;
      subtitle: string;
    }
  | {
      mode: "container-logs";
      serverId: string;
      containerId: string;
      logName?: string;
      title: string;
      subtitle: string;
    }
  | {
      mode: "stack-logs";
      serverId: string;
      appId: string;
      name: string;
      title: string;
      subtitle: string;
    }
  | {
      mode: "deploy-service";
      serverId: string;
      serviceType: string;
      instanceName: string;
      parameters: Record<string, string>;
      title: string;
      subtitle: string;
    }
  | {
      mode: "rollback-app";
      serverId: string;
      appId: string;
      title: string;
      subtitle: string;
    };
