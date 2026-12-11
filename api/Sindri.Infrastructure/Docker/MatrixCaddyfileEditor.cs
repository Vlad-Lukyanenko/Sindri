using System.Text;

namespace Sindri.Infrastructure.Docker;

/// <summary>
/// Pure Caddyfile parser/editor for inserting and removing the managed Sindri MatrixRTC
/// routing block (`# BEGIN SINDRI MATRIX-RTC` .. `# END SINDRI MATRIX-RTC`) inside a
/// domain site block without corrupting surrounding directives.
/// </summary>
public static class MatrixCaddyfileEditor
{
    public const string BeginMarker = "# BEGIN SINDRI MATRIX-RTC";
    public const string EndMarker = "# END SINDRI MATRIX-RTC";

    public static string? UpdateMatrixRtcCaddyfile(string content, string matrixDomain, bool enable)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var rawLines = normalized.Split('\n').ToList();

        // 1. Strip any existing managed MatrixRTC marker block idempotently
        var cleaned = new List<string>(rawLines.Count);
        var insideManagedBlock = false;
        foreach (var line in rawLines)
        {
            var trimmed = line.Trim();
            if (!insideManagedBlock && string.Equals(trimmed, BeginMarker, StringComparison.Ordinal))
            {
                insideManagedBlock = true;
                continue;
            }

            if (insideManagedBlock)
            {
                if (string.Equals(trimmed, EndMarker, StringComparison.Ordinal))
                {
                    insideManagedBlock = false;
                }
                continue;
            }

            cleaned.Add(line);
        }

        if (!enable)
        {
            return string.Join('\n', cleaned);
        }

        // 2. Locate the <matrixDomain> site block at brace depth 0
        var depth = 0;
        var siteStart = -1;
        var siteEnd = -1;

        for (var i = 0; i < cleaned.Count; i++)
        {
            var line = cleaned[i];
            var (opens, closes) = InspectCaddyBraces(line);

            if (depth == 0 && opens > 0 && CaddySiteHeaderMatchesDomain(line, matrixDomain))
            {
                siteStart = i;
            }

            depth = Math.Max(0, depth + opens - closes);

            if (siteStart >= 0 && depth == 0)
            {
                siteEnd = i;
                break;
            }
        }

        if (siteStart < 0 || siteEnd < 0)
        {
            return null;
        }

        // 3. Find the catch-all reverse_proxy (or bare handle {) at depth == 1 inside the site block
        var insertIndex = siteEnd;
        var indent = "    ";
        var innerDepth = 1;

        for (var i = siteStart + 1; i < siteEnd; i++)
        {
            var line = cleaned[i];
            var trimmed = line.Trim();
            if (innerDepth == 1 && !string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith('#'))
            {
                var leadingLen = line.Length - line.TrimStart().Length;
                if (leadingLen > 0)
                {
                    indent = line[..leadingLen];
                }

                if (trimmed.StartsWith("reverse_proxy ", StringComparison.Ordinal)
                    || trimmed.StartsWith("reverse_proxy\t", StringComparison.Ordinal)
                    || string.Equals(trimmed, "handle {", StringComparison.Ordinal))
                {
                    insertIndex = i;
                    break;
                }
            }

            var (opens, closes) = InspectCaddyBraces(line);
            innerDepth = Math.Max(0, innerDepth + opens - closes);
        }

        var wellKnownJson =
            $"{{\"m.homeserver\":{{\"base_url\":\"https://{matrixDomain}\"}},\"org.matrix.msc4143.rtc_foci\":[{{\"type\":\"livekit\",\"livekit_service_url\":\"https://{matrixDomain}/livekit/jwt\"}}]}}";

        var blockLines = new[]
        {
            $"{indent}{BeginMarker}",
            $"{indent}handle /.well-known/matrix/client {{",
            $"{indent}    header Content-Type application/json",
            $"{indent}    header Access-Control-Allow-Origin *",
            $"{indent}    respond `{wellKnownJson}` 200",
            $"{indent}}}",
            $"{indent}handle_path /livekit/jwt/* {{",
            $"{indent}    reverse_proxy {AppComposeGenerator.MatrixLkJwtContainerName}:8080",
            $"{indent}}}",
            $"{indent}handle_path /livekit/sfu/* {{",
            $"{indent}    reverse_proxy {AppComposeGenerator.MatrixLiveKitContainerName}:7880",
            $"{indent}}}",
            $"{indent}{EndMarker}"
        };

        cleaned.InsertRange(insertIndex, blockLines);
        return string.Join('\n', cleaned);
    }

    public static (int Opens, int Closes) InspectCaddyBraces(string line)
    {
        var sb = new StringBuilder(line.Length);
        var inBacktick = false;
        var inDoubleQuote = false;
        var escaped = false;

        foreach (var ch in line)
        {
            if (inBacktick)
            {
                if (ch == '`') inBacktick = false;
                continue;
            }

            if (inDoubleQuote)
            {
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (ch == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (ch == '"') inDoubleQuote = false;
                continue;
            }

            if (ch == '#')
            {
                break;
            }

            if (ch == '`')
            {
                inBacktick = true;
                continue;
            }

            if (ch == '"')
            {
                inDoubleQuote = true;
                continue;
            }

            sb.Append(ch);
        }

        var stripped = sb.ToString().Trim();
        var opens = stripped.EndsWith('{') && (stripped.Length == 1 || char.IsWhiteSpace(stripped[^2])) ? 1 : 0;
        var closes = stripped.StartsWith('}') && (stripped.Length == 1 || char.IsWhiteSpace(stripped[1])) ? 1 : 0;
        return (opens, closes);
    }

    public static bool CaddySiteHeaderMatchesDomain(string line, string matrixDomain)
    {
        var braceIdx = line.IndexOf('{');
        var header = (braceIdx >= 0 ? line[..braceIdx] : line).Trim();
        if (string.IsNullOrWhiteSpace(header) || header.StartsWith('#'))
        {
            return false;
        }

        var tokens = header.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var rawToken in tokens)
        {
            var token = rawToken;
            if (token.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                token = token["https://".Length..];
            }
            else if (token.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                token = token["http://".Length..];
            }

            var colonIdx = token.IndexOf(':');
            if (colonIdx > 0)
            {
                token = token[..colonIdx];
            }

            if (string.Equals(token, matrixDomain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
