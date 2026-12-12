using System.Net;
using System.Net.Sockets;

namespace Sindri.Infrastructure.Security;

/// <summary>
/// Creates <see cref="SocketsHttpHandler"/> instances that disable redirects and pin
/// DNS resolution through <see cref="HostGuardService.ResolveAndValidateHostAsync"/> inside
/// <c>ConnectCallback</c>, preventing DNS rebinding / SSRF TOCTOU on outbound HTTP requests.
/// </summary>
public static class SafeHttpHandlerFactory
{
    public static SocketsHttpHandler Create(HostGuardService hostGuard)
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = async (context, ct) =>
            {
                var pinnedIp = await hostGuard.ResolveAndValidateHostAsync(
                    context.DnsEndPoint.Host,
                    isAdmin: false,
                    ct);
                if (pinnedIp is null)
                {
                    throw new HostResolutionException($"Could not resolve hostname '{context.DnsEndPoint.Host}'.");
                }

                var socket = new Socket(pinnedIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(pinnedIp, context.DnsEndPoint.Port), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }
}
