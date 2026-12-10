using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Security;

namespace Sindri.Infrastructure.Backups;

public sealed record RcloneRemoteConfig(
    string IniContent,
    IReadOnlyDictionary<string, string> AuxiliaryFiles,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// rclone-backed storage abstraction. Credentials are decrypted in-memory only, obscubated
/// where required, and passed to rclone via <c>RCLONE_CONFIG_SINDRI_*</c> environment
/// variables (local operations) or a temporary read-only config file mounted into the
/// one-shot <c>rclone/rclone</c> container (remote VM streaming). Secret values are never
/// written to the VM disk outside a transient, mode-700 directory.
/// </summary>
public sealed class BackupStorageService(
    AppDbContext db,
    SecretProtector secretProtector,
    SystemSettingsService systemSettings,
    IConfiguration configuration,
    ILogger<BackupStorageService> logger)
{
    private const string RemoteName = "SINDRI";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private string RclonePath => configuration["Backup:RclonePath"] ?? "rclone";

    // ------------------------------------------------------------------ creds
    public string EncryptCredentials(object credentials) =>
        secretProtector.Protect(JsonSerializer.Serialize(credentials));

    public T DecryptCredentials<T>(BackupDestination destination)
    {
        var json = secretProtector.Unprotect(destination.EncryptedCredentialsJson);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidOperationException("Stored destination credentials are empty.");
    }

    private static List<string> SecretValues(object creds)
    {
        var values = new List<string>();
        switch (creds)
        {
            case S3Credentials s3:
                Add(values, s3.AccessKeyId, s3.SecretAccessKey);
                break;
            case SftpCredentials sftp:
                Add(values, sftp.Password, sftp.Passphrase, sftp.PrivateKey);
                break;
            case WebDavCredentials webdav:
                Add(values, webdav.Password, webdav.BearerToken);
                break;
            case GoogleDriveCredentials g:
                Add(values, g.RefreshToken, g.AccessToken);
                break;
        }

        return values;
    }

    private static void Add(List<string> list, params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v) && v!.Length >= 4)
            {
                list.Add(v);
            }
        }
    }

    // ----------------------------------------------------------- path helpers
    public static string CombineRel(string? basePath, string relativePath)
    {
        var segments = new List<string>();
        if (!string.IsNullOrWhiteSpace(basePath))
        {
            segments.AddRange(basePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        segments.AddRange(relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (segments.Count == 0)
        {
            return string.Empty;
        }

        foreach (var s in segments)
        {
            if (s == "." || s == ".." || s.Any(char.IsControl))
            {
                throw new ArgumentException($"Invalid remote path segment '{s}'.");
            }
        }

        return string.Join('/', segments);
    }

    public static string? ParentDirectory(string remotePath)
    {
        var idx = remotePath.LastIndexOf('/');
        return idx <= 0 ? null : remotePath[..idx];
    }

    // -------------------------------------------------------------- rclone cfg
    public async Task<RcloneRemoteConfig> BuildConfigAsync(
        BackupDestination destination, string configDir, CancellationToken ct)
    {
        var remote = destination.ProviderType.ToLowerInvariant();
        var aux = new Dictionary<string, string>(StringComparer.Ordinal);
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [$"RCLONE_CONFIG_{RemoteName}_TYPE"] = remote
        };
        var ini = new StringBuilder();
        ini.AppendLine($"[{RemoteName}]");
        ini.AppendLine($"type = {remote}");

        switch (BackupProviderType(destination))
        {
            case BackupProviderTypes.GoogleDrive:
            {
                var creds = DecryptCredentials<GoogleDriveCredentials>(destination);
                var (clientId, clientSecret) = await systemSettings.GetGoogleOAuthCredentialsAsync(ct);
                if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
                {
                    throw new InvalidOperationException("Google OAuth Client ID/Secret are not configured on this panel.");
                }

                var token = new
                {
                    access_token = creds.AccessToken ?? string.Empty,
                    token_type = "Bearer",
                    refresh_token = creds.RefreshToken,
                    expiry = creds.TokenExpiryUtc?.ToString("o") ?? "2000-01-01T00:00:00Z"
                };

                env[$"RCLONE_CONFIG_{RemoteName}_CLIENT_ID"] = clientId;
                env[$"RCLONE_CONFIG_{RemoteName}_CLIENT_SECRET"] = clientSecret;
                env[$"RCLONE_CONFIG_{RemoteName}_SCOPE"] = "drive.file";
                env[$"RCLONE_CONFIG_{RemoteName}_TOKEN"] = JsonSerializer.Serialize(token);

                ini.AppendLine($"client_id = {clientId}");
                ini.AppendLine($"client_secret = {clientSecret}");
                ini.AppendLine("scope = drive.file");
                ini.AppendLine($"token = {JsonSerializer.Serialize(token)}");
                break;
            }

            case BackupProviderTypes.S3:
            {
                var creds = DecryptCredentials<S3Credentials>(destination);
                var obscured = await ObscureAsync(creds.SecretAccessKey, ct);

                env[$"RCLONE_CONFIG_{RemoteName}_ACCESS_KEY_ID"] = creds.AccessKeyId;
                env[$"RCLONE_CONFIG_{RemoteName}_SECRET_ACCESS_KEY"] = obscured;
                env[$"RCLONE_CONFIG_{RemoteName}_REGION"] = creds.Region;
                if (!string.IsNullOrWhiteSpace(creds.Endpoint))
                {
                    env[$"RCLONE_CONFIG_{RemoteName}_ENDPOINT"] = creds.Endpoint;
                }

                ini.AppendLine($"access_key_id = {creds.AccessKeyId}");
                ini.AppendLine($"secret_access_key = {obscured}");
                ini.AppendLine($"region = {creds.Region}");
                if (!string.IsNullOrWhiteSpace(creds.Endpoint))
                {
                    ini.AppendLine($"endpoint = {creds.Endpoint}");
                }

                if (!string.IsNullOrWhiteSpace(creds.Provider))
                {
                    env[$"RCLONE_CONFIG_{RemoteName}_PROVIDER"] = creds.Provider;
                    ini.AppendLine($"provider = {creds.Provider}");
                }

                break;
            }

            case BackupProviderTypes.Sftp:
            {
                var creds = DecryptCredentials<SftpCredentials>(destination);
                var port = creds.Port > 0 ? creds.Port : 22;
                env[$"RCLONE_CONFIG_{RemoteName}_HOST"] = creds.Host;
                env[$"RCLONE_CONFIG_{RemoteName}_PORT"] = port.ToString();
                env[$"RCLONE_CONFIG_{RemoteName}_USER"] = creds.Username;
                ini.AppendLine($"host = {creds.Host}");
                ini.AppendLine($"port = {port}");
                ini.AppendLine($"user = {creds.Username}");

                if (!string.IsNullOrWhiteSpace(creds.PrivateKey))
                {
                    aux["id_rsa"] = creds.PrivateKey;
                    var keyFile = $"{configDir}/id_rsa";
                    env[$"RCLONE_CONFIG_{RemoteName}_KEY_FILE"] = keyFile;
                    env[$"RCLONE_CONFIG_{RemoteName}_KEY_USE_AGENT"] = "false";
                    ini.AppendLine($"key_file = {keyFile}");
                    ini.AppendLine("key_use_agent = false");
                    if (!string.IsNullOrWhiteSpace(creds.Passphrase))
                    {
                        var obs = await ObscureAsync(creds.Passphrase, ct);
                        ini.AppendLine($"key_pass = {obs}");
                    }
                }
                else
                {
                    var obs = await ObscureAsync(creds.Password ?? string.Empty, ct);
                    env[$"RCLONE_CONFIG_{RemoteName}_PASS"] = obs;
                    ini.AppendLine($"pass = {obs}");
                }

                if (!string.IsNullOrWhiteSpace(creds.KnownHosts))
                {
                    aux["known_hosts"] = creds.KnownHosts;
                    var kh = $"{configDir}/known_hosts";
                    env[$"RCLONE_CONFIG_{RemoteName}_KNOWN_HOSTS_FILE"] = kh;
                    ini.AppendLine($"known_hosts_file = {kh}");
                }

                break;
            }

            case BackupProviderTypes.WebDav:
            {
                var creds = DecryptCredentials<WebDavCredentials>(destination);
                env[$"RCLONE_CONFIG_{RemoteName}_URL"] = creds.Url;
                ini.AppendLine($"url = {creds.Url}");
                if (!string.IsNullOrWhiteSpace(creds.Vendor))
                {
                    env[$"RCLONE_CONFIG_{RemoteName}_VENDOR"] = creds.Vendor;
                    ini.AppendLine($"vendor = {creds.Vendor}");
                }

                if (!string.IsNullOrWhiteSpace(creds.BearerToken))
                {
                    env[$"RCLONE_CONFIG_{RemoteName}_BEARER_TOKEN"] = creds.BearerToken;
                    ini.AppendLine($"bearer_token = {creds.BearerToken}");
                }
                else
                {
                    env[$"RCLONE_CONFIG_{RemoteName}_USER"] = creds.Username ?? string.Empty;
                    var obs = await ObscureAsync(creds.Password ?? string.Empty, ct);
                    env[$"RCLONE_CONFIG_{RemoteName}_PASS"] = obs;
                    ini.AppendLine($"user = {creds.Username ?? string.Empty}");
                    ini.AppendLine($"pass = {obs}");
                }

                break;
            }

            default:
                throw new InvalidOperationException($"Unsupported provider '{destination.ProviderType}'.");
        }

        return new RcloneRemoteConfig(ini.ToString(), aux, env);
    }

    private static string BackupProviderType(BackupDestination d) => d.ProviderType;

    private async Task<string> ObscureAsync(string secret, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return string.Empty;
        }

        var (exit, stdOut, _) = await RunBinaryAsync("rclone", ["obscure", "-"], secret, ct);
        return exit == 0 ? stdOut.Trim() : throw new InvalidOperationException("Failed to obscure a credential with rclone.");
    }

    // ---------------------------------------------------------------- test
    public async Task<(bool Success, string Message)> TestAsync(
        BackupDestination destination, CancellationToken ct)
    {
        var testRel = CombineRel(destination.BasePath, $".sindri-test/{Guid.NewGuid():N}.txt");
        var payload = $"sindri-test-{Guid.NewGuid():N}";

        try
        {
            await UploadTextAsync(destination, testRel, payload, ct);
            var downloaded = await DownloadTextAsync(destination, testRel, ct);
            if (!string.Equals(downloaded.Trim(), payload, StringComparison.Ordinal))
            {
                return (false, "Round-trip verification failed: file content did not match.");
            }
        }
        finally
        {
            try
            {
                await DeleteAsync(destination, testRel, ct);
            }
            catch
            {
                // Best-effort cleanup of the test file.
            }
        }

        return (true, "Storage is writable and readable.");
    }

    // ---------------------------------------------------------------- commands
    public Task UploadTextAsync(BackupDestination destination, string remoteRelPath, string content, CancellationToken ct) =>
        RunWithDestinationAsync(destination, ["rcat", "--non-interactive", $"{RemoteName}:{remoteRelPath}"], content, ct);

    public async Task<string> DownloadTextAsync(BackupDestination destination, string remoteRelPath, CancellationToken ct)
    {
        var (exit, stdOut, stdErr) = await RunWithDestinationAsync(
            destination, ["cat", "--non-interactive", $"{RemoteName}:{remoteRelPath}"], null, ct);
        if (exit != 0)
        {
            throw new InvalidOperationException($"Failed to read '{remoteRelPath}': {Redact(destination, stdErr)}");
        }

        return stdOut;
    }

    public async Task DeleteAsync(BackupDestination destination, string remoteRelPath, CancellationToken ct)
    {
        var (exit, _, stdErr) = await RunWithDestinationAsync(
            destination, ["deletefile", "--non-interactive", $"{RemoteName}:{remoteRelPath}"], null, ct);
        if (exit != 0 && !stdErr.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Failed to delete '{remoteRelPath}': {Redact(destination, stdErr)}");
        }
    }

    public async Task PurgeDirectoryAsync(BackupDestination destination, string remoteRelPath, CancellationToken ct)
    {
        var (exit, _, stdErr) = await RunWithDestinationAsync(
            destination, ["purge", "--non-interactive", $"{RemoteName}:{remoteRelPath}"], null, ct);
        if (exit != 0 && !stdErr.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Failed to purge '{remoteRelPath}': {Redact(destination, stdErr)}");
        }
    }

    public async Task<long?> SizeAsync(BackupDestination destination, string remoteRelPath, CancellationToken ct)
    {
        var (exit, stdOut, _) = await RunWithDestinationAsync(
            destination, ["size", "--non-interactive", "--json", $"{RemoteName}:{remoteRelPath}"], null, ct);
        if (exit != 0)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(stdOut);
            if (doc.RootElement.TryGetProperty("bytes", out var bytes) && bytes.TryGetInt64(out var size))
            {
                return size;
            }
        }
        catch
        {
            // ignore
        }

        return null;
    }

    public async Task<IReadOnlyList<string>> ListDirectoryAsync(
        BackupDestination destination, string remoteRelDir, CancellationToken ct)
    {
        var (exit, stdOut, _) = await RunWithDestinationAsync(
            destination, ["lsf", "--dirs-only", "--non-interactive", $"{RemoteName}:{remoteRelDir}"], null, ct);
        if (exit != 0)
        {
            return [];
        }

        return stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // ----------------------------------------------------------------- runners
    private async Task<(int Exit, string StdOut, string StdErr)> RunWithDestinationAsync(
        BackupDestination destination, IReadOnlyList<string> args, string? stdin, CancellationToken ct)
    {
        var extract = Path.Combine(Path.GetTempPath(), $"SindriBackup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(extract);
        try
        {
            var config = await BuildConfigAsync(destination, extract, ct);
            foreach (var (name, content) in config.AuxiliaryFiles)
            {
                File.WriteAllText(Path.Combine(extract, name), content);
            }

            var (exit, stdOut, stdErr) = await RunBinaryInnerAsync(config.Environment, args, stdin, ct);
            return (exit, stdOut, Redact(destination, stdErr));
        }
        finally
        {
            try
            {
                Directory.Delete(extract, recursive: true);
            }
            catch
            {
                // Best-effort temp dir cleanup.
            }
        }
    }

    private async Task<(int Exit, string StdOut, string StdErr)> RunBinaryAsync(
        string fileName, IReadOnlyList<string> args, string? stdin, CancellationToken ct)
    {
        return await RunBinaryInnerAsync(new Dictionary<string, string>(), args, stdin, ct);
    }

    private async Task<(int Exit, string StdOut, string StdErr)> RunBinaryInnerAsync(
        IReadOnlyDictionary<string, string> env, IReadOnlyList<string> args, string? stdin, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = RclonePath,
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in env)
        {
            startInfo.Environment[key] = value;
        }

        using var process = new Process { StartInfo = startInfo };
        using var cancelReg = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // ignore
            }
        });

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Could not start the rclone process.");
            }

            Task<string> outTask;
            Task<string> errTask;

            if (stdin is not null && startInfo.RedirectStandardInput)
            {
                await process.StandardInput.WriteAsync(stdin.AsMemory(), ct);
                process.StandardInput.Close();
            }

            outTask = process.StandardOutput.ReadToEndAsync(ct);
            errTask = process.StandardError.ReadToEndAsync(ct);

            await process.WaitForExitAsync(ct);
            var stdOut = await outTask;
            var stdErr = await errTask;
            return (process.ExitCode, stdOut, stdErr);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            throw new InvalidOperationException(
                "The 'rclone' binary is not installed on the SindriLab host. Install it or set Backup:RclonePath.");
        }
    }

    public string RedactError(BackupDestination destination, string text) => Redact(destination, text);

    private string Redact(BackupDestination destination, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = text;
        try
        {
            object creds = BackupProviderType(destination) switch
            {
                BackupProviderTypes.GoogleDrive => DecryptCredentials<GoogleDriveCredentials>(destination),
                BackupProviderTypes.S3 => DecryptCredentials<S3Credentials>(destination),
                BackupProviderTypes.Sftp => DecryptCredentials<SftpCredentials>(destination),
                BackupProviderTypes.WebDav => DecryptCredentials<WebDavCredentials>(destination),
                _ => new { }
            };

            foreach (var secret in SecretValues(creds))
            {
                result = result.Replace(secret, "••••••••", StringComparison.Ordinal);
            }
        }
        catch
        {
            // If credentials can't be decrypted, return the (already non-secret) text as-is.
        }

        return result;
    }

    public static string RedactStatic(string text, IEnumerable<string> secrets)
    {
        var result = text;
        foreach (var secret in secrets.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            result = result.Replace(secret, "••••••••", StringComparison.Ordinal);
        }

        return result;
    }
}