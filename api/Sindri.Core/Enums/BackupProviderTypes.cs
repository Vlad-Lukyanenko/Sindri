namespace Sindri.Core.Enums;

public static class BackupProviderTypes
{
    public const string GoogleDrive = "GoogleDrive";
    public const string S3 = "S3";
    public const string Sftp = "Sftp";
    public const string WebDav = "WebDav";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        GoogleDrive, S3, Sftp, WebDav
    };

    public static bool IsValid(string? provider) =>
        !string.IsNullOrWhiteSpace(provider) && All.Contains(provider);
}