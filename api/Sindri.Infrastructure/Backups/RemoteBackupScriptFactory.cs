using System.Text;
using System.Text.RegularExpressions;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Docker;

namespace Sindri.Infrastructure.Backups;

public sealed record DbDumpScript(
    string Engine,
    string Script,
    string? Container = null,
    string? Service = null);

/// <summary>
/// Builds the remote streaming pipeline that runs on a managed VM: stage database dumps in a
/// transient temp dir, stream <c>tar --zstd</c> directly into a one-shot <c>rclone/rclone</c>
/// container via <c>rcat</c>. No combined archive is ever written to the VM disk, and the
/// rclone config is mounted read-only from a transient 0700 directory.
/// </summary>
public static class RemoteBackupScriptFactory
{
    public static string BuildBackupScript(
        Server server,
        string configDir,
        string dumpDir,
        string rcloneContainerName,
        string remotePath,
        IReadOnlyList<DbDumpScript> dumps,
        IReadOnlyList<(string Source, int Index)> volumeSources)
    {
        var docker = DockerCommandService.DockerPrefix(server);
        var sudo = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";

        var sb = new StringBuilder();
        sb.AppendLine("set -euo pipefail");
        sb.AppendLine("export LC_ALL=C");
        sb.AppendLine($"DUMPDIR={CustomAppCompose.Quote(dumpDir)}");
        sb.AppendLine($"CONFIGDIR={CustomAppCompose.Quote(configDir)}");
        sb.AppendLine($"{sudo}mkdir -p \"$DUMPDIR/db\" \"$CONFIGDIR/keys\"");
        sb.AppendLine($"{sudo}chmod 700 \"$DUMPDIR\" \"$CONFIGDIR\" \"$CONFIGDIR/keys\"");
        sb.AppendLine($"cleanup() {{ {sudo}rm -rf \"$CONFIGDIR\" \"$DUMPDIR\" 2>/dev/null || true; {docker}docker rm -f {rcloneContainerName} >/dev/null 2>&1 || true; }}");
        sb.AppendLine("trap cleanup EXIT");

        foreach (var dump in dumps)
        {
            sb.AppendLine($"echo '==> Dumping {dump.Engine}'");
            sb.AppendLine($"{dump.Script} || {{ echo 'DUMP_FAILED:{dump.Engine}' >&2; exit 1; }}");
        }

        // If a stack has no databases and no persistent volumes (which is valid for a
        // stateless app), produce a valid, empty archive rather than failing tar.
        var hasInputs = dumps.Count > 0 || volumeSources.Count > 0;
        var tarArgs = new StringBuilder();
        tarArgs.Append("--zstd --create --file=- --absolute-names ");
        if (!hasInputs)
        {
            tarArgs.Append("--files-from=/dev/null ");
        }
        if (dumps.Count > 0)
        {
            tarArgs.Append($"--transform {CustomAppCompose.Quote($"s#{Regex.Escape(dumpDir)}/db#db#")} ");
        }

        foreach (var (source, index) in volumeSources)
        {
            tarArgs.Append($"--transform {CustomAppCompose.Quote($"s#{Regex.Escape(source)}#volumes/{index}#")} ");
        }

        if (dumps.Count > 0)
        {
            tarArgs.Append($"{CustomAppCompose.Quote($"{dumpDir}/db")} ");
        }

        foreach (var (source, _) in volumeSources)
        {
            tarArgs.Append($"{CustomAppCompose.Quote(source)} ");
        }

        sb.AppendLine($"{sudo}tar {tarArgs.ToString().TrimEnd()} | {docker}docker run --rm -i --name {rcloneContainerName} " +
            "--env-file \"$CONFIGDIR/rclone.env\" -v \"$CONFIGDIR/keys:/sindri-keys:ro\" " +
            $"rclone/rclone rcat --non-interactive {CustomAppCompose.Quote($"SINDRI:{remotePath}")}");

        return sb.ToString();
    }

    public static string BuildDownloadCommand(
        Server server,
        string configDir,
        string rcloneContainerName,
        string remotePath,
        string extractDir)
    {
        var docker = DockerCommandService.DockerPrefix(server);
        var sudo = string.Equals(server.Username, "root", StringComparison.Ordinal) ? string.Empty : "sudo -n ";

        return string.Join('\n',
            "set -euo pipefail",
            "export LC_ALL=C",
            "umask 077",
            $"CONFIGDIR={CustomAppCompose.Quote(configDir)}",
            $"EXTRACT={CustomAppCompose.Quote(extractDir)}",
            "ARCHIVE=\"$EXTRACT.tar.zst\"",
            $"{sudo}mkdir -p \"$EXTRACT\" \"$CONFIGDIR/keys\"",
            $"{sudo}chmod 700 \"$EXTRACT\" \"$CONFIGDIR\" \"$CONFIGDIR/keys\"",
            $"cleanup() {{ {sudo}rm -rf \"$CONFIGDIR\" \"$ARCHIVE\" 2>/dev/null || true; {docker}docker rm -f {rcloneContainerName} >/dev/null 2>&1 || true; }}",
            "trap cleanup EXIT",
            $"{docker}docker run --rm -i --name {rcloneContainerName} " +
            "--env-file \"$CONFIGDIR/rclone.env\" -v \"$CONFIGDIR/keys:/sindri-keys:ro\" " +
            $"rclone/rclone cat --non-interactive {CustomAppCompose.Quote($"SINDRI:{remotePath}")} > \"$ARCHIVE\"",
            "if ! tar --zstd -tvf \"$ARCHIVE\" | awk '$1 !~ /^[-d]/ { exit 1 } { p = $6; for (i = 7; i <= NF; i++) p = p \" \" $i; sub(/^\\.\\//, \"\", p); if (p ~ /^\\// || p ~ /(^|\\/)\\.\\.(\\/|$)/) exit 1; if (p != \"\" && p !~ /^(db|volumes)(\\/|$)/) exit 1 }'; then echo 'Unsafe archive entry detected.' >&2; exit 1; fi",
            $"{sudo}tar --zstd --extract --no-overwrite-dir --no-same-owner --no-same-permissions --file=\"$ARCHIVE\" --directory=\"$EXTRACT\"",
            "rm -f \"$ARCHIVE\"");
    }
}