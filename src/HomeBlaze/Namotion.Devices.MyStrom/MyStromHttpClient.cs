namespace Namotion.Devices.MyStrom;

internal static class MyStromHttpClient
{
    private static readonly SocketsHttpHandler SharedHandler = CreateHandler();

    /// <summary>Creates a client for requests to a switch. All clients share their connections.</summary>
    public static HttpClient Create() => new(SharedHandler, disposeHandler: false);

    // No redirects and no proxy, since either could send the API token to another host: .NET removes only the
    // Authorization header from a redirected request. AutomaticDecompression stays off: it adds an Accept-Encoding
    // header, and the CORS protection of the switch rejects requests with one.
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };
}
