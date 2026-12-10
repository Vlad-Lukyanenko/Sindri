namespace Sindri.Core.Models;

public record GeneratedSshKey(string PrivateKey, string PublicKey, string Fingerprint, string KeyType);

public record SshKeyInfo(string KeyType, string Fingerprint, string PublicKey);