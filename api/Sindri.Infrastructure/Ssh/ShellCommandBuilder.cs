namespace Sindri.Infrastructure.Ssh;

/// <summary>
/// Single source of truth for POSIX single-quoted shell arguments.
/// Rejects NUL bytes and escapes embedded single quotes safely.
/// </summary>
public static class ShellQuote
{
    public static string EscapeSingleContent(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Shell argument cannot contain NUL characters.", nameof(value));
        }

        return value.Replace("'", "'\\''", StringComparison.Ordinal);
    }

    public static string Single(string value) => $"'{EscapeSingleContent(value)}'";
}

/// <summary>
/// Builds POSIX shell commands from validated literal tokens and safely quoted arguments.
/// </summary>
public sealed class ShellCommandBuilder
{
    private readonly List<string> _parts = [];

    public ShellCommandBuilder Add(string rawToken)
    {
        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            _parts.Add(rawToken.Trim());
        }

        return this;
    }

    public ShellCommandBuilder Arg(string value)
    {
        _parts.Add(ShellQuote.Single(value));
        return this;
    }

    public ShellCommandBuilder Flag(string flag, string value)
    {
        _parts.Add(flag);
        _parts.Add(ShellQuote.Single(value));
        return this;
    }

    public string Build() => string.Join(' ', _parts);

    public override string ToString() => Build();
}
