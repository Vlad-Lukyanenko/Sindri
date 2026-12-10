namespace Sindri.Infrastructure.Ssh;

public static class SshMachineIdentity
{
    public const string ReadCommand =
        "cat /etc/machine-id 2>/dev/null || cat /var/lib/dbus/machine-id 2>/dev/null || true";

    public static string? Parse(string? output)
    {
        var machineId = output?.Trim();
        return machineId is { Length: > 0 and <= 128 } && !machineId.Any(char.IsControl) ? machineId : null;
    }
}
