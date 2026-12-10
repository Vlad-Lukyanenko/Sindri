using System.Security.Cryptography;

namespace Sindri.Infrastructure.Security;

public static class StartupSecret
{
    public static string LoadOrCreate(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, ".jwt_secret");
        if (!File.Exists(path))
        {
            // Write privately and publish the complete key without replacing a concurrent writer's key.
            var temporaryPath = Path.Combine(dataDirectory, $".jwt_secret.{Guid.NewGuid():N}.tmp");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            try
            {
                using (var writer = new StreamWriter(new FileStream(temporaryPath, options)))
                {
                    writer.WriteLine(Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
                }

                try
                {
                    File.Move(temporaryPath, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Another process already persisted the key.
                }
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }

        var secret = File.ReadAllText(path).Trim();
        return secret.Length > 0
            ? secret
            : throw new InvalidDataException($"The startup secret file is empty: {path}");
    }
}
