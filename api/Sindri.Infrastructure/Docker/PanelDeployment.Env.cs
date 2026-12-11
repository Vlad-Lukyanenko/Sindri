using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Sindri.Infrastructure.Email;

namespace Sindri.Infrastructure.Docker;

public sealed partial class PanelDeployment
{
    // Env-file concerns for the self-hosted panel. Pure/managed value decisions live
    // here so they can be unit tested without a server round-trip. The generated
    // `ConnectionStrings__DefaultConnection` is deliberately NOT persisted into .env:
    // docker-compose.yml assembles it from POSTGRES_* instead, so those keys remain
    // the single source of truth and never drift from the Npgsql connection string.

    internal const string PostgresPasswordKey = "POSTGRES_PASSWORD";
    internal const string PostgresDbKey = "POSTGRES_DB";
    internal const string PostgresUserKey = "POSTGRES_USER";

    /// <summary>
    /// Generates a URL/connection-string-safe secret equivalent to <c>openssl rand -hex 24</c>:
    /// lower-case hex only, so it can never contain <c>;</c>, <c>=</c>, <c>$</c> or quotes that
    /// would break an .env line or an Npgsql keyword=value connection string.
    /// </summary>
    internal static string GeneratePostgresPassword() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>
    /// Produces the generated-password-free template for a brand-new panel `.env`.
    /// Callers then merge this over the on-disk file (or use it verbatim on first deploy).
    /// </summary>
    internal static string BuildTemplateEnvContent(string domain, string publicUrl, SmtpOptions smtp)
    {
        var updates = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SINDRI_DOMAIN"] = domain,
            ["SINDRI_PUBLIC_URL"] = publicUrl,
            [PostgresDbKey] = "sindri",
            [PostgresUserKey] = "sindri",
        };

        if (!string.IsNullOrWhiteSpace(smtp.FromEmail) || !string.IsNullOrWhiteSpace(smtp.Username))
        {
            if (!string.IsNullOrWhiteSpace(smtp.Host))
            {
                updates["SMTP_HOST"] = smtp.Host.Trim();
            }
            if (smtp.Port > 0)
            {
                updates["SMTP_PORT"] = smtp.Port.ToString(CultureInfo.InvariantCulture);
            }
            updates["SMTP_USE_SSL"] = smtp.UseSsl ? "true" : "false";
            if (!string.IsNullOrWhiteSpace(smtp.Username))
            {
                updates["SMTP_USERNAME"] = smtp.Username.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.Password))
            {
                updates["SMTP_PASSWORD"] = smtp.Password;
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromEmail))
            {
                updates["SMTP_FROM_EMAIL"] = smtp.FromEmail.Trim();
            }
            if (!string.IsNullOrWhiteSpace(smtp.FromName))
            {
                updates["SMTP_FROM_NAME"] = smtp.FromName.Trim();
            }
        }

        return SerializeEnv(updates);
    }

    /// <summary>
    /// Merges a template over existing env content, preserving every existing line
    /// (order, comments, user values) and appending only the *missing* default keys.
    /// A fresh password is generated lazily and returned so the caller can persist it,
    /// but an already-present non-empty password is never replaced.
    /// </summary>
    internal static (string Content, string? GeneratedPassword) MergePanelEnv(string? existing, string templateContent)
    {
        var existingByKey = ParseEnv(existing);
        var templateByKey = ParseEnv(templateContent);

        // The generated password is not part of the template (it is created lazily and
        // must never replace an existing one), so handle it explicitly.
        var generatedPassword = (string?)null;
        var needsPassword = !HasNonEmpty(existingByKey, PostgresPasswordKey);
        if (needsPassword)
        {
            generatedPassword = GeneratePostgresPassword();
        }

        var missing = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in templateByKey)
        {
            if (HasNonEmpty(existingByKey, key))
            {
                continue; // keep the user's value
            }

            missing.Add(new KeyValuePair<string, string>(key, value));
        }

        if (needsPassword)
        {
            missing.Add(new KeyValuePair<string, string>(PostgresPasswordKey, generatedPassword!));
        }

        var result = new StringBuilder();
        if (existing is not null)
        {
            result.Append(existing);
            if (!existing.EndsWith('\n') && !existing.EndsWith('\r') && existing.Length > 0)
            {
                result.Append('\n');
            }
        }

        foreach (var (key, value) in missing)
        {
            result.Append(key).Append('=').Append(value).Append('\n');
        }

        return (result.ToString(), generatedPassword);
    }

    /// <summary>Serializes a managed key/value map into a stable .env body.</summary>
    private static string SerializeEnv(IDictionary<string, string> updates)
    {
        var builder = new StringBuilder();
        foreach (var update in updates)
        {
            builder.Append(update.Key).Append('=').Append(SanitizeValue(update.Value)).Append('\n');
        }

        return builder.ToString();
    }

    private static List<KeyValuePair<string, string>> ParseEnv(string? content)
    {
        var entries = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(content))
        {
            return entries;
        }

        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                continue;
            }

            entries.Add(new KeyValuePair<string, string>(line[..eqIdx].Trim(), line[(eqIdx + 1)..]));
        }

        return entries;
    }

    private static bool HasNonEmpty(IEnumerable<KeyValuePair<string, string>> entries, string key) =>
        entries.Any(e => string.Equals(e.Key, key, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(e.Value));

    private static string SanitizeValue(string value) => value.Replace("\r", "").Replace("\n", "");
}
