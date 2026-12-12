using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Sindri.Infrastructure.Persistence;
using Sindri.Infrastructure.Ssh;
using Renci.SshNet;

namespace Sindri.Infrastructure.Security;

public sealed class HostGuardException(string message = HostGuardService.RestrictedHostMessage)
    : Exception(message);

public sealed class HostResolutionException(string message)
    : Exception(message);

public sealed class HostGuardService
{
    public const string RestrictedHostMessage = "Adding the Sindri host server is restricted to administrators";
    public const string HttpClientName = "HostGuardPublicIp";

    private static readonly IPAddress StandardDockerGateway = IPAddress.Parse("172.17.0.1");
    private static readonly IPv4Subnet StandardDockerBridgeSubnet = new(IPAddress.Parse("172.17.0.0"), IPAddress.Parse("255.255.0.0"));
    private static readonly IPv4Subnet DockerPrivatePoolSubnet = new(IPAddress.Parse("172.16.0.0"), IPAddress.Parse("255.240.0.0"));
    private static readonly IPv4Subnet CarrierGradeDockerSubnet = new(IPAddress.Parse("100.64.0.0"), IPAddress.Parse("255.192.0.0"));

    private static readonly string[] PublicIpv4Endpoints =
    [
        "https://api.ipify.org",
        "https://checkip.amazonaws.com",
        "https://icanhazip.com"
    ];

    private static readonly string[] PublicIpv6Endpoints =
    [
        "https://api64.ipify.org"
    ];

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HostGuardService> _logger;
    private readonly HashSet<string> _localMachineIds;
    private readonly SemaphoreSlim _publicIpLock = new(1, 1);
    private HashSet<IPAddress>? _cachedPublicIps;

    public HostGuardService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<HostGuardService> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _localMachineIds = LoadLocalMachineIds();
    }

    public async Task WarmUpAsync(CancellationToken ct = default)
    {
        try
        {
            await GetHostPublicIpsAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not warm up public host IP cache.");
        }
    }

    public async Task EnsureAllowedHostAsync(string? rawHost, bool isAdmin, CancellationToken ct = default) =>
        await ResolveAndValidateHostAsync(rawHost, isAdmin, ct);

    /// <summary>
    /// Resolves <paramref name="rawHost"/> once, validates every returned IP against the
    /// prohibited-network blocklist for non-admins, and returns the pinned IP to connect to
    /// (or <c>null</c> for administrators, who are permitted to reach private/local hosts).
    /// </summary>
    public async Task<IPAddress?> ResolveAndValidateHostAsync(string? rawHost, bool isAdmin, CancellationToken ct = default)
    {
        if (isAdmin)
        {
            return null;
        }

        var cleanHost = NormalizeHostInput(rawHost);
        if (string.IsNullOrEmpty(cleanHost))
        {
            throw new HostResolutionException("Server host is required.");
        }

        if (IsReservedLocalHostname(cleanHost))
        {
            throw new HostGuardException();
        }

        IPAddress[] resolvedAddresses;
        if (IPAddress.TryParse(cleanHost, out var literalIp))
        {
            resolvedAddresses = [NormalizeIp(literalIp)];
        }
        else
        {
            try
            {
                var dnsResults = await Dns.GetHostAddressesAsync(cleanHost, ct);
                resolvedAddresses = dnsResults.Select(NormalizeIp).Distinct().ToArray();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                throw new HostResolutionException($"Could not resolve hostname '{cleanHost}'.");
            }

            if (resolvedAddresses.Length == 0)
            {
                throw new HostResolutionException($"Hostname '{cleanHost}' did not resolve to any IP address.");
            }
        }

        var localSnapshot = CaptureLocalNetworkSnapshot();
        var publicIps = await GetHostPublicIpsAsync(ct);

        foreach (var ip in resolvedAddresses)
        {
            if (IsProhibitedIp(ip, localSnapshot, publicIps))
            {
                throw new HostGuardException();
            }
        }

        return resolvedAddresses.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork)
            ?? resolvedAddresses[0];
    }

    public async Task EnsureRemoteMachineAllowedAsync(
        SshClient client,
        bool isAdmin,
        CancellationToken ct = default)
    {
        if (isAdmin || _localMachineIds.Count == 0)
        {
            return;
        }

        await ReadAllowedMachineIdAsync(client, isAdmin, ct);
    }

    internal async Task<string?> ReadAllowedMachineIdAsync(SshClient client, bool isAdmin, CancellationToken ct)
    {
        using var cmd = client.CreateCommand(SshMachineIdentity.ReadCommand);
        using var cancelReg = ct.Register(() =>
        {
            try { cmd.CancelAsync(); } catch { /* ignore */ }
            try { if (client.IsConnected) client.Disconnect(); } catch { /* ignore */ }
        });

        var output = await Task.Run(() => cmd.Execute(), ct).WaitAsync(ct);
        var remoteMachineId = NormalizeMachineId(output);
        if (!isAdmin && remoteMachineId.Length > 0 && _localMachineIds.Contains(remoteMachineId))
        {
            try
            {
                if (client.IsConnected)
                {
                    client.Disconnect();
                }
            }
            catch
            {
                // Ignore disconnect errors when aborting prohibited session
            }

            throw new HostGuardException();
        }

        return SshMachineIdentity.Parse(output);
    }

    public async Task EnsureRemoteMachineAllowedAsync(
        SshClientService ssh,
        Server server,
        bool isAdmin,
        CancellationToken ct = default)
    {
        if (!isAdmin && _localMachineIds.Count > 0)
        {
            await ReadAllowedMachineIdAsync(ssh, server, isAdmin, ct);
        }
    }

    public async Task<string?> ReadAllowedMachineIdAsync(
        ISshRunner ssh, Server server, bool isAdmin, CancellationToken ct, TimeSpan? connectTimeout = null)
    {
        var result = await ssh.RunCommandAsync(server, SshMachineIdentity.ReadCommand, ct, connectTimeout);
        if (!isAdmin && _localMachineIds.Contains(NormalizeMachineId(result.StdOut)))
        {
            throw new HostGuardException();
        }

        return SshMachineIdentity.Parse(result.StdOut);
    }

    // Allow registration before SSH is ready while still enforcing the host guard on reachable VMs.
    public async Task<string?> TryReadAllowedMachineIdAsync(
        ISshRunner ssh,
        Server server,
        bool isAdmin,
        CancellationToken ct)
    {
        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        probeCts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            return await ReadAllowedMachineIdAsync(ssh, server, isAdmin, probeCts.Token, TimeSpan.FromSeconds(4));
        }
        catch (Exception ex) when (ex is not HostGuardException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private bool IsReservedLocalHostname(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "localhost.localdomain", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "host.docker.internal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "gateway.docker.internal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "sindrilab-panel", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var machineName = Environment.MachineName?.Trim();
        if (!string.IsNullOrWhiteSpace(machineName)
            && string.Equals(host, machineName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var panelDomain in GetConfiguredPanelDomains())
        {
            if (string.Equals(host, panelDomain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<string> GetConfiguredPanelDomains()
    {
        var sindriDomain = _configuration["SINDRI_DOMAIN"]?.Trim();
        if (!string.IsNullOrWhiteSpace(sindriDomain))
        {
            yield return sindriDomain.TrimEnd('.');
        }

        var publicUrl = _configuration["SINDRI_PUBLIC_URL"] ?? _configuration["App:PublicBaseUrl"];
        if (!string.IsNullOrWhiteSpace(publicUrl)
            && Uri.TryCreate(publicUrl.Trim(), UriKind.Absolute, out var uri)
            && !string.IsNullOrWhiteSpace(uri.Host)
            && !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            yield return uri.Host.TrimEnd('.');
        }
    }

    private static bool IsProhibitedIp(
        IPAddress ip,
        LocalNetworkSnapshot local,
        HashSet<IPAddress> publicIps)
    {
        if (IPAddress.IsLoopback(ip)
            || ip.Equals(IPAddress.Any)
            || ip.Equals(IPAddress.IPv6Any))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            // 0.0.0.0/8 ("this network" — routes to loopback on Linux)
            // 10.0.0.0/8 (RFC1918 private)
            // 100.64.0.0/10 (CGNAT / shared address space & Docker pools)
            // 127.0.0.0/8 (loopback)
            // 169.254.0.0/16 (IPv4 link-local & cloud instance metadata)
            // 172.16.0.0/12 (RFC1918 private & Docker bridges)
            // 192.168.0.0/16 (RFC1918 private)
            // 224.0.0.0/4 & 240.0.0.0/4 (multicast / reserved / broadcast)
            if (bytes[0] == 0
                || bytes[0] == 10
                || (bytes[0] == 100 && (bytes[1] & 0xC0) == 64)
                || bytes[0] == 127
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] >= 224)
            {
                return true;
            }

            if (ip.Equals(StandardDockerGateway) || StandardDockerBridgeSubnet.Contains(ip))
            {
                return true;
            }

            foreach (var subnet in local.DockerSubnets)
            {
                if (subnet.Contains(ip))
                {
                    return true;
                }
            }
        }
        else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var bytes = ip.GetAddressBytes();
            // fc00::/7 (IPv6 ULA), fe80::/10 (link-local), ff00::/8 (multicast)
            if ((bytes[0] & 0xFE) == 0xFC
                || ip.IsIPv6LinkLocal
                || (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80)
                || bytes[0] == 0xFF)
            {
                return true;
            }

            // 64:ff9b::/96 (NAT64 well-known prefix embedding IPv4 in bytes 12..15)
            if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B
                && bytes[4] == 0 && bytes[5] == 0 && bytes[6] == 0 && bytes[7] == 0
                && bytes[8] == 0 && bytes[9] == 0 && bytes[10] == 0 && bytes[11] == 0)
            {
                var embedded = new IPAddress(bytes[12..16]);
                if (IsProhibitedIp(embedded, local, publicIps))
                {
                    return true;
                }
            }

            // 2002::/16 (6to4 embedding IPv4 in bytes 2..5)
            if (bytes[0] == 0x20 && bytes[1] == 0x02)
            {
                var embedded = new IPAddress(bytes[2..6]);
                if (IsProhibitedIp(embedded, local, publicIps))
                {
                    return true;
                }
            }
        }

        if (local.InterfaceAndGatewayIps.Contains(ip))
        {
            return true;
        }

        if (publicIps.Contains(ip))
        {
            return true;
        }

        return false;
    }

    private static LocalNetworkSnapshot CaptureLocalNetworkSnapshot()
    {
        var ips = new HashSet<IPAddress> { StandardDockerGateway };
        var dockerSubnets = new List<IPv4Subnet> { StandardDockerBridgeSubnet };
        var runningInContainer = File.Exists("/.dockerenv");

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                IPInterfaceProperties props;
                try
                {
                    props = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                var isDockerNic = IsDockerInterfaceName(nic.Name);

                foreach (var unicast in props.UnicastAddresses)
                {
                    var addr = NormalizeIp(unicast.Address);
                    ips.Add(addr);

                    if (addr.AddressFamily == AddressFamily.InterNetwork && unicast.IPv4Mask is not null)
                    {
                        var maskBytes = unicast.IPv4Mask.GetAddressBytes();
                        if (maskBytes.Any(b => b != 0))
                        {
                            var inContainerBridge = runningInContainer
                                && (DockerPrivatePoolSubnet.Contains(addr) || CarrierGradeDockerSubnet.Contains(addr));
                            if (isDockerNic || inContainerBridge)
                            {
                                dockerSubnets.Add(new IPv4Subnet(addr, unicast.IPv4Mask));
                            }
                        }
                    }
                }

                if (runningInContainer || isDockerNic)
                {
                    foreach (var gw in props.GatewayAddresses)
                    {
                        var gwAddr = NormalizeIp(gw.Address);
                        if (!gwAddr.Equals(IPAddress.Any) && !gwAddr.Equals(IPAddress.IPv6Any))
                        {
                            ips.Add(gwAddr);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore platform network enumeration errors; loopback/public IP/machine-id checks still apply
        }

        return new LocalNetworkSnapshot(ips, dockerSubnets);
    }

    private static bool IsDockerInterfaceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.StartsWith("docker", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("br-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("veth", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("podman", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("cni", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<HashSet<IPAddress>> GetHostPublicIpsAsync(CancellationToken ct)
    {
        var cached = _cachedPublicIps;
        if (cached is not null)
        {
            return MergeConfiguredPublicIps(cached);
        }

        await _publicIpLock.WaitAsync(ct);
        try
        {
            if (_cachedPublicIps is not null)
            {
                return MergeConfiguredPublicIps(_cachedPublicIps);
            }

            var discovered = new HashSet<IPAddress>();
            var configuredExplicit = ParseConfiguredHostIps();
            foreach (var ip in configuredExplicit)
            {
                discovered.Add(ip);
            }

            // Resolve configured panel domains (e.g. panel.sindrilab.com) if set
            foreach (var domain in GetConfiguredPanelDomains())
            {
                try
                {
                    var domainIps = await Dns.GetHostAddressesAsync(domain, ct);
                    foreach (var ip in domainIps)
                    {
                        discovered.Add(NormalizeIp(ip));
                    }
                }
                catch
                {
                    // Ignore panel domain DNS lookup failure
                }
            }

            // If SINDRI_HOST_IP was not explicitly configured, auto-detect external public IP once and cache it
            if (configuredExplicit.Count == 0)
            {
                var ipv4 = await ProbeExternalIpAsync(PublicIpv4Endpoints, AddressFamily.InterNetwork, ct);
                if (ipv4 is not null)
                {
                    discovered.Add(ipv4);
                }

                var ipv6 = await ProbeExternalIpAsync(PublicIpv6Endpoints, AddressFamily.InterNetworkV6, ct);
                if (ipv6 is not null)
                {
                    discovered.Add(ipv6);
                }
            }

            _cachedPublicIps = discovered;
            return MergeConfiguredPublicIps(discovered);
        }
        finally
        {
            _publicIpLock.Release();
        }
    }

    private HashSet<IPAddress> MergeConfiguredPublicIps(HashSet<IPAddress> cached)
    {
        var configured = ParseConfiguredHostIps();
        if (configured.Count == 0)
        {
            return cached;
        }

        var merged = new HashSet<IPAddress>(cached);
        foreach (var ip in configured)
        {
            merged.Add(ip);
        }

        return merged;
    }

    private List<IPAddress> ParseConfiguredHostIps()
    {
        var raw = _configuration["SINDRI_HOST_IP"] ?? _configuration["HostGuard:PublicIp"];
        var list = new List<IPAddress>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return list;
        }

        foreach (var part in raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(part, out var parsed))
            {
                list.Add(NormalizeIp(parsed));
            }
        }

        return list;
    }

    private async Task<IPAddress?> ProbeExternalIpAsync(
        string[] endpoints,
        AddressFamily expectedFamily,
        CancellationToken ct)
    {
        using var client = _httpClientFactory.CreateClient(HttpClientName);
        foreach (var url in endpoints)
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromSeconds(2.5));
            try
            {
                var body = (await client.GetStringAsync(url, probeCts.Token)).Trim();
                if (IPAddress.TryParse(body, out var ip))
                {
                    var normalized = NormalizeIp(ip);
                    if (normalized.AddressFamily == expectedFamily || expectedFamily == AddressFamily.InterNetworkV6)
                    {
                        return normalized;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Try next external IP provider or fall back gracefully if offline
            }
        }

        return null;
    }

    private static HashSet<string> LoadLocalMachineIds()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in new[] { "/etc/host-machine-id", "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            try
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var id = NormalizeMachineId(File.ReadAllText(path));
                if (!string.IsNullOrEmpty(id))
                {
                    ids.Add(id);
                }
            }
            catch
            {
                // Ignore unreadable files
            }
        }

        return ids;
    }

    private static string NormalizeMachineId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var firstLine = raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        return string.IsNullOrWhiteSpace(firstLine) ? string.Empty : firstLine.Trim().ToLowerInvariant();
    }

    private static string NormalizeHostInput(string? rawHost)
    {
        var trimmed = (rawHost ?? string.Empty).Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1].Trim();
        }

        if (trimmed.EndsWith('.'))
        {
            trimmed = trimmed[..^1];
        }

        if (trimmed.Length == 0 || trimmed.Any(char.IsWhiteSpace) || trimmed.Any(char.IsControl)
            || trimmed.Contains('/') || trimmed.Contains('@'))
        {
            return string.Empty;
        }

        return trimmed;
    }

    private static IPAddress NormalizeIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            return ip.MapToIPv4();
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0)
        {
            return new IPAddress(ip.GetAddressBytes());
        }

        return ip;
    }

    private readonly record struct IPv4Subnet
    {
        private readonly uint _network;
        private readonly uint _mask;

        public IPv4Subnet(IPAddress address, IPAddress mask)
        {
            _mask = ToUInt32(mask);
            _network = ToUInt32(address) & _mask;
        }

        public bool Contains(IPAddress candidate)
        {
            if (candidate.AddressFamily != AddressFamily.InterNetwork || _mask == 0)
            {
                return false;
            }

            return (ToUInt32(candidate) & _mask) == _network;
        }

        private static uint ToUInt32(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }
    }

    private sealed record LocalNetworkSnapshot(
        HashSet<IPAddress> InterfaceAndGatewayIps,
        List<IPv4Subnet> DockerSubnets);
}
