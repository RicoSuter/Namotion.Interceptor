namespace Namotion.Devices.Shelly.Authentication;

internal static class ShellyHttpClient
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Gets the client for all requests with a password.</summary>
    public static HttpClient WithPassword { get; } = Create(hasPassword: true);

    /// <summary>Gets the client for commands without a password. Polls without one use the clients of the factory.</summary>
    public static HttpClient ForOpenCommands { get; } = Create(hasPassword: false);

    public static SocketsHttpHandler CreateHandler(bool hasPassword) => new()
    {
        // Either could pass a command or the answer to a challenge to another host.
        AllowAutoRedirect = !hasPassword,
        UseProxy = !hasPassword,
        UseCookies = false,
        ConnectTimeout = Timeout,

        // Every request has its own connection: a command is lost when a pooled one closes as it is sent, because it
        // must not be sent again.
        PooledConnectionLifetime = TimeSpan.Zero
    };

    private static HttpClient Create(bool hasPassword) => new(CreateHandler(hasPassword)) { Timeout = Timeout };
}
