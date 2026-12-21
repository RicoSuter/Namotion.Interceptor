using Microsoft.Extensions.Logging.Abstractions;

namespace Namotion.Devices.Wallbox.Tests.Testing;

internal static class TestCharger
{
    public const string SerialNumber = "100001";

    public static string SignIn => CreateSignIn("test-token");

    /// <summary>
    /// Creates the answer to a sign-in with the given access token, valid for an hour.
    /// </summary>
    public static string CreateSignIn(string token) =>
        "{\"data\":{\"attributes\":{\"token\":\"" + token + "\",\"ttl\":" + DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() + "}}}";

    /// <summary>
    /// Creates a charger whose cloud answers with the given functions. A command is answered with an empty object by default.
    /// </summary>
    public static (WallboxCharger Charger, StubHandler Handler) Create(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var signIn = SignIn;
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            "https://user-api.wall-box.com/users/signin" => Task.FromResult(signIn),
            var uri when uri.Contains("/chargers/status/") => readStatus(),
            var uri when uri.Contains("/charger-charging-sessions") => readSessions?.Invoke() ?? Task.FromResult("{}"),
            _ => sendCommand?.Invoke() ?? Task.FromResult("{}")
        });
        var clientFactory = new StubHttpClientFactory(handler);
        var charger = new WallboxCharger(clientFactory, NullLogger<WallboxCharger>.Instance) { SerialNumber = SerialNumber };
        charger.SetClient(new WallboxClient(clientFactory, "user@example.com", "password"));
        return (charger, handler);
    }

    /// <summary>
    /// Creates a charger that has answered once, because it accepts no command before, through a client that the handler does not see.
    /// </summary>
    public static async Task<(WallboxCharger Charger, StubHandler Handler)> CreateAnsweredAsync(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var (charger, handler) = Create(readStatus, readSessions, sendCommand);
        var (_, answering) = Create(() => Task.FromResult("""{"status_id":194}"""));
        var client = new WallboxClient(new StubHttpClientFactory(handler), "user@example.com", "password");
        charger.SetClient(new WallboxClient(new StubHttpClientFactory(answering), "user@example.com", "password"));
        await charger.PollAsync(CancellationToken.None);
        charger.SetClient(client);
        return (charger, handler);
    }
}
