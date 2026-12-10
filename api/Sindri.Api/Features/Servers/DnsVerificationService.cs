using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using DevOpsTools.Api.Features.Apps;

namespace DevOpsTools.Api.Features.Servers;

public sealed class DnsVerificationService(HttpClient client)
{
    private const string CloudflareEndpoint = "https://cloudflare-dns.com/dns-query";
    private const string GoogleEndpoint = "https://dns.google/resolve";
    private const int A = 1;
    private const int Aaaa = 28;

    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            // Dial the resolver IP directly while retaining its hostname for TLS validation.
            var ip = context.DnsEndPoint.Host switch
            {
                "cloudflare-dns.com" => IPAddress.Parse("1.1.1.1"),
                "dns.google" => IPAddress.Parse("8.8.8.8"),
                _ => throw new HttpRequestException("Unknown DNS resolver.")
            };
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(ip, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    };

    public static string? NormalizeDomain(string input)
    {
        var host = input.Trim();
        if (host.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            host = host[8..];
        else if (host.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            host = host[7..];

        var suffix = host.IndexOfAny(['/', '?', '#']);
        if (suffix >= 0)
            host = host[..suffix];

        var port = host.IndexOf(':');
        if (port >= 0)
        {
            if (!ushort.TryParse(host.AsSpan(port + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return null;
            host = host[..port];
        }

        if (host.EndsWith('.'))
            host = host[..^1];

        var baseHost = host.StartsWith("*.") ? host[2..] : host;
        if (host.Length > 253 || baseHost.Length == 0 || baseHost.Any(char.IsWhiteSpace)
            || !WebAppValidators.IsValidDomain(baseHost))
            return null;

        return host.ToLowerInvariant();
    }

    public async Task<DnsVerificationResult> VerifyAsync(string domain, string serverHost, CancellationToken ct)
    {
        var queryName = domain;
        if (domain.StartsWith("*."))
        {
            var suffix = domain[2..];
            var label = $"sindri-check-{Guid.NewGuid():N}";
            queryName = $"{label[..Math.Min(label.Length, 252 - suffix.Length)]}.{suffix}";
        }

        var domainLookup = ResolveAsync(queryName, ct);
        var expectedLookup = IPAddress.TryParse(serverHost, out var serverIp)
            ? Task.FromResult(new[] { NormalizeIp(serverIp) })
            : ResolveServerHostAsync(serverHost, ct);

        var (actual, complete) = await domainLookup;
        var expected = await expectedLookup;
        var expectedIp = expected.FirstOrDefault(actual.Contains) ?? expected.FirstOrDefault();

        var (status, message) = (expectedIp, actual.Length, complete) switch
        {
            (null, _, _) => ("Error", "The server hostname did not resolve to an IP address."),
            (_, 0, true) => ("NotFound", "Public DNS returned no A or AAAA records."),
            _ when actual.Any(ip => !expected.Contains(ip)) =>
                ("Mismatch", "At least one public DNS record points to a different IP address."),
            (_, _, false) => ("Error", "Public DNS could not verify both A and AAAA records. Try again."),
            _ => ("Matched", "Public DNS points to the server.")
        };
        return new DnsVerificationResult(domain, expectedIp?.ToString(),
            actual.Select(ip => ip.ToString()).ToArray(), status, status == "Matched", message);
    }

    private async Task<IPAddress[]> ResolveServerHostAsync(string host, CancellationToken ct)
    {
        var (addresses, _) = await ResolveAsync(host, ct);
        return addresses;
    }

    private async Task<(IPAddress[] Addresses, bool Complete)> ResolveAsync(string name, CancellationToken ct)
    {
        var answers = await Task.WhenAll(
            QueryAsync(CloudflareEndpoint, name, A, ct),
            QueryAsync(CloudflareEndpoint, name, Aaaa, ct),
            QueryAsync(GoogleEndpoint, name, A, ct),
            QueryAsync(GoogleEndpoint, name, Aaaa, ct));

        var addresses = answers.OfType<IPAddress[]>().SelectMany(ips => ips).Distinct().ToArray();
        var complete = (answers[0] is not null || answers[2] is not null)
            && (answers[1] is not null || answers[3] is not null);
        return (addresses, complete);
    }

    private async Task<IPAddress[]?> QueryAsync(string endpoint, string name, int type, CancellationToken ct)
    {
        try
        {
            var answer = await client.GetFromJsonAsync<DnsAnswer>(
                $"{endpoint}?name={Uri.EscapeDataString(name)}&type={type}", ct);
            if (answer is null || answer.Tc || answer.Status is not (0 or 3))
                return null;
            if (answer.Status == 3)
                return [];

            var family = type == A ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6;
            var addresses = new List<IPAddress>();
            foreach (var record in answer.Answer ?? [])
            {
                if (record.Type == type && IPAddress.TryParse(record.Data, out var ip) && ip.AddressFamily == family)
                    addresses.Add(NormalizeIp(ip));
            }
            return addresses.ToArray();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static IPAddress NormalizeIp(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    private sealed record DnsAnswer(int? Status, bool Tc, DnsRecord[]? Answer);
    private sealed record DnsRecord(int Type, string Data);
}
