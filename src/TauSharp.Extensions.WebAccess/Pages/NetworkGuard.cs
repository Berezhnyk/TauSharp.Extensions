using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using TauSharp.Extensions.WebAccess.Search;

namespace TauSharp.Extensions.WebAccess.Pages;

/// <summary>
/// Keeps <c>web_fetch</c> out of the user's own computer and network, where a web page could otherwise send the agent: to routers,
/// databases and the services that hand out cloud keys. Names are checked by the address they lead to.
/// </summary>
sealed class NetworkGuard(Func<IReadOnlyList<string>> allowedHosts, Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null)
{
    readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve = resolve ?? Dns.GetHostAddressesAsync;
    /// <summary>The proxies of the requests so far. They may be in the user's own network.</summary>
    readonly ConcurrentDictionary<(string Host, int Port), bool> _proxies = [];

    bool IsAllowed(string host) => allowedHosts().Any(h => string.Equals(h.Trim().Trim('[', ']'), host, StringComparison.OrdinalIgnoreCase));

    static string HostOf(Uri url) => url.IdnHost.Trim('[', ']').TrimEnd('.');

    /// <summary>Throws when the address is not one that may be opened. Runs before each request, also after a redirect.</summary>
    /// <param name="proxy">The proxy that the request will go through.</param>
    public async Task CheckAsync(Uri url, Uri? proxy, CancellationToken ct)
    {
        if (proxy is not null) _proxies[(HostOf(proxy).ToLowerInvariant(), proxy.Port)] = true;
        if (url.Scheme is not ("http" or "https")) throw new WebAccessException($"Only http and https addresses can be read, not {url.Scheme}.");
        try { await AddressesAsync(HostOf(url), ct); }
        // Behind a proxy, names often cannot be resolved here.
        catch (SocketException) when (proxy is not null) { }
        catch (SocketException e) { throw new WebAccessException($"The address of {url.Host} was not found: {e.Message}", e); }
    }

    async Task<IPAddress[]> AddressesAsync(string host, CancellationToken ct)
    {
        var allowed = IsAllowed(host);
        if (!allowed && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))) throw Blocked(host);
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await _resolve(host, ct);
        if (!allowed && addresses.Any(a => !IsPublic(a))) throw Blocked(host);
        return addresses;
    }

    static WebAccessException Blocked(string host) => new($"{host} is in the user's own network, which web_fetch does not open. The user can allow it under allowedHosts in web-access.json.");

    /// <summary>Connects to an address that was checked, so that a name cannot lead elsewhere the second time it is resolved.</summary>
    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']').TrimEnd('.');
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (_proxies.ContainsKey((host.ToLowerInvariant(), context.DnsEndPoint.Port))) await socket.ConnectAsync(context.DnsEndPoint, ct);
            else await socket.ConnectAsync(await AddressesAsync(host, ct), context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, true);
        }
        catch { socket.Dispose(); throw; }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (b.Length == 4)
            return !(b[0] is 0 or 10 or 127 or >= 224
                || b[0] == 100 && b[1] is >= 64 and <= 127
                || b[0] == 169 && b[1] == 254
                || b[0] == 172 && b[1] is >= 16 and <= 31
                || b[0] == 192 && b[1] == 168
                || b[0] == 192 && b[1] == 0 && b[2] is 0 or 2
                || b[0] == 198 && b[1] is 18 or 19);
        // Addresses that contain an IPv4 address: 64:ff9b::/96 (NAT64) and 2002::/16 (6to4).
        if (b.AsSpan(0, 12).SequenceEqual(new byte[] { 0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0 })) return IsPublic(new IPAddress(b.AsSpan(12, 4)));
        if (b[0] == 0x20 && b[1] == 0x02) return IsPublic(new IPAddress(b.AsSpan(2, 4)));
        // Only 2000::/3 is given out for the internet.
        return (b[0] & 0xe0) == 0x20;
    }
}
