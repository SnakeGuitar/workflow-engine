using System.Net;
using System.Net.Sockets;

namespace WorkflowEngine.Infrastructure;

public sealed class PrivateNetworkException() : Exception("Webhooks cannot call addresses in a private network.");

/// <summary>Creates the client for third parties. It can keep webhooks away from the network that hosts the engine.</summary>
internal static class OutgoingNetwork
{
    internal static HttpClient CreateClient(Uri simulator, bool blockPrivate, bool reuseConnections = true)
    {
        // .NET can repeat a request when a reused connection was closed, which calls without deduplication must avoid.
        var lifetime = reuseConnections ? TimeSpan.FromMinutes(5) : TimeSpan.Zero;
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
            PooledConnectionLifetime = lifetime };
        if (blockPrivate)
            handler.ConnectCallback = async (context, cancellation) =>
            {
                var target = context.DnsEndPoint;
                var addresses = await Dns.GetHostAddressesAsync(target.Host, cancellation);
                var trusted = target.Port == simulator.Port && target.Host.Equals(simulator.Host, StringComparison.OrdinalIgnoreCase);
                if (!trusted && addresses.Any(IsPrivate)) throw new PrivateNetworkException();
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    // Connects to the checked addresses, so a second DNS answer cannot change the destination.
                    await socket.ConnectAsync(addresses, target.Port, cancellation);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static readonly IPNetwork[] PrivateNetworks = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24",
        "192.168.0.0/16", "198.18.0.0/15", "224.0.0.0/3", "::/127", "64:ff9b::/96", "fc00::/7", "fe80::/10", "ff00::/8"
    }.Select(network => IPNetwork.Parse(network)).ToArray();

    internal static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return PrivateNetworks.Any(network => network.Contains(address));
    }
}
