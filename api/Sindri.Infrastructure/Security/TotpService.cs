using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Sindri.Infrastructure.Security;

/// <summary>
/// RFC 6238 TOTP implementation (HMAC-SHA1, 6 digits, 30-second step) with Base32 secrets
/// and single-use recovery codes.
/// </summary>
public sealed class TotpService : ITotpService
{
    private const int SecretByteLength = 20;
    private const int PeriodSeconds = 30;
    private const int Digits = 6;
    private const int DigitsModulus = 1_000_000;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public string GenerateSecret()
    {
        Span<byte> bytes = stackalloc byte[SecretByteLength];
        RandomNumberGenerator.Fill(bytes);
        return EncodeBase32(bytes);
    }

    public string BuildOtpAuthUri(string email, string secret) =>
        $"otpauth://totp/Sindri:{Uri.EscapeDataString(email)}?secret={secret}&issuer=Sindri&digits={Digits}&period={PeriodSeconds}";

    public long GetTimeStep(DateTimeOffset utcNow)
    {
        var unix = utcNow.ToUnixTimeSeconds();
        return unix >= 0 ? unix / PeriodSeconds : ((unix + 1) / PeriodSeconds) - 1;
    }

    public string ComputeCode(string base32Secret, long timeStep)
    {
        var key = DecodeBase32(base32Secret);
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, timeStep);

        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(key, counter, hash);

        var offset = hash[^1] & 0x0F;
        var binaryCode = ((hash[offset] & 0x7F) << 24)
            | ((hash[offset + 1] & 0xFF) << 16)
            | ((hash[offset + 2] & 0xFF) << 8)
            | (hash[offset + 3] & 0xFF);

        var otp = binaryCode % DigitsModulus;
        return otp.ToString("D6", CultureInfo.InvariantCulture);
    }

    public bool ValidateCode(
        string base32Secret,
        string code,
        out long matchedTimeStep,
        DateTimeOffset? utcNow = null,
        int allowedDriftSteps = 1)
    {
        matchedTimeStep = 0;
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        Span<char> normalized = stackalloc char[Digits];
        var len = 0;
        foreach (var ch in code)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }
            if (ch < '0' || ch > '9' || len >= Digits)
            {
                return false;
            }
            normalized[len++] = ch;
        }

        if (len != Digits)
        {
            return false;
        }

        Span<byte> submittedBytes = stackalloc byte[Digits];
        for (var i = 0; i < Digits; i++)
        {
            submittedBytes[i] = (byte)normalized[i];
        }

        var currentStep = GetTimeStep(utcNow ?? DateTimeOffset.UtcNow);
        var matched = false;
        Span<byte> expectedBytes = stackalloc byte[Digits];

        for (var drift = -allowedDriftSteps; drift <= allowedDriftSteps; drift++)
        {
            var candidateStep = currentStep + drift;
            var expectedCode = ComputeCode(base32Secret, candidateStep);
            for (var i = 0; i < Digits; i++)
            {
                expectedBytes[i] = (byte)expectedCode[i];
            }

            if (CryptographicOperations.FixedTimeEquals(expectedBytes, submittedBytes) && !matched)
            {
                matched = true;
                matchedTimeStep = candidateStep;
            }
        }

        return matched;
    }

    public IReadOnlyList<string> GenerateRecoveryCodes(int count = 8)
    {
        var codes = new List<string>(count);
        Span<char> chars = stackalloc char[9];
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                chars[j] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
            }
            chars[4] = '-';
            for (var j = 5; j < 9; j++)
            {
                chars[j] = RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)];
            }
            codes.Add(new string(chars));
        }

        return codes;
    }

    public string HashRecoveryCode(string code)
    {
        var normalized = NormalizeRecoveryCode(code);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(hash);
    }

    public int FindMatchingRecoveryCodeIndex(string code, IReadOnlyList<string> storedHashes)
    {
        if (string.IsNullOrWhiteSpace(code) || storedHashes.Count == 0)
        {
            return -1;
        }

        var normalized = NormalizeRecoveryCode(code);
        if (normalized.Length == 0)
        {
            return -1;
        }

        var targetHashBytes = Encoding.UTF8.GetBytes(HashRecoveryCode(normalized));
        var matchedIndex = -1;

        for (var i = 0; i < storedHashes.Count; i++)
        {
            var stored = storedHashes[i];
            if (string.IsNullOrEmpty(stored))
            {
                continue;
            }

            var storedBytes = Encoding.UTF8.GetBytes(stored);
            if (storedBytes.Length == targetHashBytes.Length
                && CryptographicOperations.FixedTimeEquals(storedBytes, targetHashBytes)
                && matchedIndex < 0)
            {
                matchedIndex = i;
            }
        }

        return matchedIndex;
    }

    private static string NormalizeRecoveryCode(string code)
    {
        var sb = new StringBuilder(code.Length);
        foreach (var ch in code)
        {
            if (ch == '-' || char.IsWhiteSpace(ch))
            {
                continue;
            }
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    private static string EncodeBase32(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var outputLength = (data.Length * 8 + 4) / 5;
        var result = new char[outputLength];
        var buffer = 0;
        var bitsLeft = 0;
        var index = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                result[index++] = Base32Alphabet[(buffer >> bitsLeft) & 0x1F];
            }
        }

        if (bitsLeft > 0)
        {
            result[index++] = Base32Alphabet[(buffer << (5 - bitsLeft)) & 0x1F];
        }

        return new string(result, 0, index);
    }

    private static byte[] DecodeBase32(string base32)
    {
        if (string.IsNullOrWhiteSpace(base32))
        {
            return [];
        }

        var output = new List<byte>((base32.Length * 5) / 8);
        var buffer = 0;
        var bitsLeft = 0;

        foreach (var raw in base32)
        {
            if (raw == '=' || raw == '-' || char.IsWhiteSpace(raw))
            {
                continue;
            }

            var ch = char.ToUpperInvariant(raw);
            var val = ch switch
            {
                >= 'A' and <= 'Z' => ch - 'A',
                >= '2' and <= '7' => ch - '2' + 26,
                _ => throw new FormatException($"Invalid Base32 character '{raw}'.")
            };

            buffer = (buffer << 5) | val;
            bitsLeft += 5;

            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        return [.. output];
    }
}
