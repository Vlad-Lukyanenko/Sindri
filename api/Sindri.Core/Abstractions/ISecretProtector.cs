namespace Sindri.Core.Abstractions;

public interface ISecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string ciphertext);

    string? ProtectOptional(string? plaintext);

    string? UnprotectOptional(string? ciphertext);
}