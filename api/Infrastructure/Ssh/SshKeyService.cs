using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;
using Renci.SshNet;

namespace DevOpsTools.Api.Infrastructure.Ssh;

public record GeneratedSshKey(string PrivateKey, string PublicKey, string Fingerprint, string KeyType);

public record SshKeyInfo(string KeyType, string Fingerprint, string PublicKey);

/// <summary>Generates OpenSSH ed25519 key pairs (BouncyCastle, no temp files) and inspects existing keys.</summary>
public static partial class SshKeyService
{
    public static GeneratedSshKey GenerateEd25519(string serverName)
    {
        var comment = "sindri-" + SanitizeComment(serverName);

        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();

        var pubBlob = Concat(Str("ssh-ed25519"), Str(pub));

        var check = new byte[4];
        RandomNumberGenerator.Fill(check);
        var privBlock = Concat(
            check, check,
            Str("ssh-ed25519"),
            Str(pub),
            Str(Concat(priv, pub)),
            Str(Encoding.UTF8.GetBytes(comment)));
        var pad = (8 - privBlock.Length % 8) % 8;
        var padding = new byte[pad];
        for (var i = 0; i < pad; i++) padding[i] = (byte)(i + 1);
        privBlock = Concat(privBlock, padding);

        var body = Concat(
            Encoding.ASCII.GetBytes("openssh-key-v1\0"),
            Str("none"), Str("none"), Str(Array.Empty<byte>()),
            U32(1),
            Str(pubBlob),
            Str(privBlock));

        var b64 = Convert.ToBase64String(body);
        var sb = new StringBuilder("-----BEGIN OPENSSH PRIVATE KEY-----\n");
        for (var i = 0; i < b64.Length; i += 70)
            sb.Append(b64, i, Math.Min(70, b64.Length - i)).Append('\n');
        sb.Append("-----END OPENSSH PRIVATE KEY-----\n");

        var publicKey = $"ssh-ed25519 {Convert.ToBase64String(pubBlob)} {comment}";
        return new GeneratedSshKey(sb.ToString(), publicKey, Fingerprint(pubBlob), "ed25519");
    }

    /// <summary>Derives key type, fingerprint and public key line from a private key. Throws if unparsable.</summary>
    public static SshKeyInfo Inspect(string privateKey, string? passphrase, string comment)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(privateKey));
        var keyFile = string.IsNullOrEmpty(passphrase)
            ? new PrivateKeyFile(stream)
            : new PrivateKeyFile(stream, passphrase);
        var algorithm = keyFile.HostKeyAlgorithms.First();
        var blob = algorithm.Data;
        var name = algorithm.Name;
        var type = name switch
        {
            "ssh-ed25519" => "ed25519",
            "ssh-rsa" or "rsa-sha2-256" or "rsa-sha2-512" => "rsa",
            _ when name.StartsWith("ecdsa-", StringComparison.Ordinal) => "ecdsa",
            _ => name
        };
        // The public-key blob always starts with its own type string.
        var blobType = Encoding.ASCII.GetString(blob, 4, (int)ReadU32(blob));
        var line = $"{blobType} {Convert.ToBase64String(blob)} {SanitizeComment(comment)}";
        return new SshKeyInfo(type, Fingerprint(blob), line);
    }

    public static string SanitizeComment(string value)
    {
        var cleaned = CommentRegex().Replace(value ?? string.Empty, "-").Trim('-');
        return cleaned.Length == 0 ? "server" : cleaned;
    }

    private static string Fingerprint(byte[] blob) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');

    private static uint ReadU32(byte[] data) =>
        (uint)(data[0] << 24 | data[1] << 16 | data[2] << 8 | data[3]);

    private static byte[] U32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    private static byte[] Str(string s) => Str(Encoding.ASCII.GetBytes(s));

    private static byte[] Str(byte[] data) => Concat(U32((uint)data.Length), data);

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    [GeneratedRegex("[^A-Za-z0-9._-]+")]
    private static partial Regex CommentRegex();
}
