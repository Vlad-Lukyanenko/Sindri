using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sindri.Infrastructure.Security;

/// <summary>
/// Portable passphrase-based encryption for the infrastructure blueprint. Uses a
/// JSON envelope (PBKDF2-SHA256 key derivation + AES-256-GCM) so the resulting file
/// remains restorable on a different SindriLab installation.
/// </summary>
public static class BlueprintCrypto
{
    public const string Format = "sindri-blueprint";
    public const int CurrentSchemaVersion = 1;
    public const string AssociatedData = "SindriLab.Blueprint.v1";
    public const int MinPassphraseLength = 12;

    public static string? ValidatePassphrase(string? passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            return "A passphrase is required to encrypt exported secrets.";
        }

        if (passphrase.Trim().Length < MinPassphraseLength)
        {
            return $"Passphrase must be at least {MinPassphraseLength} characters long.";
        }

        return null;
    }
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int Iterations = 210_000;
    private const int KeySize = 32;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static bool LooksEncrypted(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(content);
            return doc.RootElement.TryGetProperty("format", out var fmt)
                && string.Equals(fmt.GetString(), Format, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static string Encrypt(string plaintextJson, string passphrase)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = DeriveKey(passphrase, salt);

        var plaintext = Encoding.UTF8.GetBytes(plaintextJson);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.UTF8.GetBytes(AssociatedData));

        var envelope = new Dictionary<string, object>
        {
            ["format"] = Format,
            ["schemaVersion"] = CurrentSchemaVersion,
            ["encryption"] = new Dictionary<string, object>
            {
                ["algorithm"] = "AES-256-GCM",
                ["kdf"] = "PBKDF2-SHA256",
                ["iterations"] = Iterations,
                ["salt"] = Convert.ToBase64String(salt),
                ["nonce"] = Convert.ToBase64String(nonce)
            },
            ["ciphertext"] = Convert.ToBase64String(ciphertext),
            ["tag"] = Convert.ToBase64String(tag)
        };

        return JsonSerializer.Serialize(envelope, Json);
    }

    public static string Decrypt(string envelopeJson, string passphrase)
    {
        using var doc = JsonDocument.Parse(envelopeJson);
        var root = doc.RootElement;

        var format = root.TryGetProperty("format", out var f) ? f.GetString() : null;
        if (!string.Equals(format, Format, StringComparison.Ordinal)
            || !root.TryGetProperty("encryption", out var encryption)
            || !root.TryGetProperty("ciphertext", out var cipherEl)
            || !root.TryGetProperty("tag", out var tagEl))
        {
            throw new InvalidDataException("The file is not a valid SindriLab blueprint envelope.");
        }

        var salt = Convert.FromBase64String(encryption.GetProperty("salt").GetString()!);
        var nonce = Convert.FromBase64String(encryption.GetProperty("nonce").GetString()!);
        var ciphertext = Convert.FromBase64String(cipherEl.GetString()!);
        var tag = Convert.FromBase64String(tagEl.GetString()!);

        var key = DeriveKey(passphrase, salt);
        var plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(key, tag.Length);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, Encoding.UTF8.GetBytes(AssociatedData));

        return Encoding.UTF8.GetString(plaintext);
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            passphrase,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);
}