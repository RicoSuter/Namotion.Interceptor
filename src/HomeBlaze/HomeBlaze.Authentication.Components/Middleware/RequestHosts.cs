using System.Net;
using Microsoft.AspNetCore.Http;

namespace HomeBlaze.Authentication.Components.Middleware;

/// <summary>Decides which requests the setting <see cref="AuthenticationOptions.AutoSignIn"/> accepts by the host they name.</summary>
internal static class RequestHosts
{
    /// <summary>Whether <paramref name="request"/> names the server as <c>localhost</c> or by an IPv4 or IPv6 address, with any port.</summary>
    // Stops DNS rebinding: when a foreign web page makes its own host name point to this server, the browser lets the page
    // read the answers, and only the name in the request gives it away. A page that requests localhost or an address
    // instead stays a foreign origin, which cannot read them.
    public static bool IsLocalhostOrAddress(HttpRequest request)
    {
        var host = request.Host.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out _);
    }
}
