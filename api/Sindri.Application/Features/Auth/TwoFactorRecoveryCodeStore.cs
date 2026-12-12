using System.Text.Json;

namespace Sindri.Application.Features.Auth;

/// <summary>
/// Serializes and counts SHA-256 recovery code hashes stored in <see cref="AppUser.RecoveryCodesHashesJson"/>.
/// </summary>
public static class TwoFactorRecoveryCodeStore
{
    public static List<string> ParseHashes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static int Count(string? json) => ParseHashes(json).Count;

    public static string SerializeHashes(IEnumerable<string> hashes) =>
        JsonSerializer.Serialize(hashes);
}
