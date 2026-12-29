using System.Net;
using System.Net.Sockets;

namespace GodValley.Web.Services;

public static class VisitorAddress
{
    /// <summary>
    /// The visitor's public network address, or null when only a private one is known. That is the proxy's own address when it
    /// doesn't pass on the visitor's, and everyone would share it.
    /// </summary>
    public static string? Of(HttpContext context)
    {
        if (context.Connection.RemoteIpAddress is not { } ip) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return IPAddress.IsLoopback(ip) || b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168)
                   || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and < 128) ? null : ip.ToString();
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return null;
        // One connection usually gets a whole /64, so count that as one visitor.
        Array.Clear(b, 8, 8);
        return new IPAddress(b).ToString();
    }
}
