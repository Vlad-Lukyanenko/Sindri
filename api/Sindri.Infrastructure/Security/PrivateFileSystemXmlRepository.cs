using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Sindri.Infrastructure.Security;

/// <summary>
/// Wraps <see cref="FileSystemXmlRepository"/> to enforce <c>0700</c> on the key-ring
/// directory and <c>0600</c> on every <c>key-*.xml</c> file on Unix hosts.
/// </summary>
public sealed class PrivateFileSystemXmlRepository(
    DirectoryInfo directory,
    ILoggerFactory loggerFactory) : IXmlRepository
{
    private readonly FileSystemXmlRepository _inner = new(directory, loggerFactory);

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        EnsureDirectoryAndKeyPermissions(directory.FullName);
        return _inner.GetAllElements();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        EnsureDirectoryAndKeyPermissions(directory.FullName);
        _inner.StoreElement(element, friendlyName);
        EnforceKeyFilePermissions(directory.FullName);
    }

    public static void EnsureDirectoryAndKeyPermissions(string keysDirectory)
    {
        Directory.CreateDirectory(keysDirectory);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                keysDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore when host filesystem/bind-mount disallows chmod; permissions are handled by entrypoint.
        }

        EnforceKeyFilePermissions(keysDirectory);
    }

    private static void EnforceKeyFilePermissions(string keysDirectory)
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists(keysDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(keysDirectory, "*.xml"))
        {
            try
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (UnauthorizedAccessException)
            {
                // Ignore when host filesystem/bind-mount disallows chmod.
            }
        }
    }
}
