using System.Reactive.Concurrency;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Devices.Wallbox.Tests.Testing;

internal static class TestCharger
{
    public const string SerialNumber = "100001";

    public const string SignInUrl = "https://user-api.wall-box.com/users/signin";

    public const string RefreshUrl = "https://user-api.wall-box.com/users/refresh-token";

    public static string SignIn => CreateSignIn("test-token");

    /// <summary>
    /// Creates the answer to a sign-in with the given access token, valid for an hour, and with the given refresh token, valid for a day.
    /// </summary>
    public static string CreateSignIn(string token, string? refreshToken = null) =>
        "{\"data\":{\"attributes\":{\"token\":\"" + token + "\",\"ttl\":" + DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds() +
        (refreshToken is null
            ? string.Empty
            : ",\"refresh_token\":\"" + refreshToken + "\",\"refresh_token_ttl\":" + DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds()) +
        "}}}";

    /// <summary>
    /// Creates a client whose requests the handler answers.
    /// </summary>
    public static WallboxClient CreateClient(HttpMessageHandler handler) =>
        new(new StubHttpClientFactory(handler), "user@example.com", "password");

    /// <summary>
    /// Creates a charger without a client, for a test that sets its values directly. A request fails.
    /// </summary>
    public static WallboxCharger CreateWithoutCloud() =>
        new(new StubHttpClientFactory(new StubHandler(string (request) => throw new InvalidOperationException($"Unexpected request to {request.RequestUri}."))),
            NullLogger<WallboxCharger>.Instance);

    /// <summary>
    /// Creates a charger whose cloud answers with the given functions. A command is answered with an empty object by default.
    /// </summary>
    public static (WallboxCharger Charger, StubHandler Handler) Create(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var signIn = SignIn;
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            SignInUrl => Task.FromResult(signIn),
            var uri when uri.Contains("/chargers/status/") => readStatus(),
            var uri when uri.Contains("/charger-charging-sessions") => readSessions?.Invoke() ?? Task.FromResult("{}"),
            _ => sendCommand?.Invoke() ?? Task.FromResult("{}")
        });
        var charger = new WallboxCharger(new StubHttpClientFactory(handler), NullLogger<WallboxCharger>.Instance) { SerialNumber = SerialNumber };
        charger.SetClient(CreateClient(handler));
        return (charger, handler);
    }

    /// <summary>
    /// Creates a charger that has answered once, because it accepts no command before, through a client that the handler does not see.
    /// </summary>
    public static async Task<(WallboxCharger Charger, StubHandler Handler)> CreateAnsweredAsync(
        Func<Task<string>> readStatus, Func<Task<string>>? readSessions = null, Func<Task<string>>? sendCommand = null)
    {
        var (charger, handler) = Create(readStatus, readSessions, sendCommand);
        var signIn = SignIn;
        charger.SetClient(CreateClient(new StubHandler(request => request.RequestUri!.AbsoluteUri == SignInUrl ? signIn : """{"status_id":194}""")));
        await charger.PollAsync(CancellationToken.None);
        charger.SetClient(CreateClient(handler));
        return (charger, handler);
    }

    /// <summary>
    /// Polls on a thread of its own, which also runs the change observers of the writes that the poll applies, and waits for it.
    /// </summary>
    public static Task PollOnDedicatedThreadAsync(WallboxCharger charger) =>
        DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => charger.PollAsync(CancellationToken.None).GetAwaiter().GetResult(), "poll")
            .WaitAsync(TestTimeouts.Default);

    /// <summary>
    /// Runs the action in a change observer of the property, once, at its first change.
    /// </summary>
    public static void RunOnFirstChange(WallboxCharger charger, string propertyName, Action action)
    {
        var isArmed = 1;
        charger.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == propertyName && Interlocked.Exchange(ref isArmed, 0) == 1)
            {
                action();
            }
        };
    }

    /// <summary>
    /// Gets the requests received so far without the sign-ins.
    /// </summary>
    public static string[] GetRequestsWithoutSignIn(StubHandler handler) =>
        [.. handler.Requests.Where(request => !request.Contains(SignInUrl, StringComparison.Ordinal))];

    /// <summary>
    /// Calls the observer with every change of the charger, also of a derived property, on the thread that writes it.
    /// </summary>
    public static IDisposable ObserveChanges(WallboxCharger charger, Action<SubjectPropertyChange> observer)
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking();
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        return context.GetPropertyChangeObservable(ImmediateScheduler.Instance).Subscribe(observer);
    }

    /// <summary>
    /// Calls the operation that the given name stands for: pause, resume, current (10 A), lock, unlock, price, icp, ecosmart, reboot, firmware, or
    /// toggle-port, lock-port and unlock-port for the charge port.
    /// </summary>
    public static Task SendAsync(WallboxCharger charger, string command, CancellationToken cancellationToken) => command switch
    {
        "pause" => charger.PauseChargingAsync(cancellationToken),
        "resume" => charger.ResumeChargingAsync(cancellationToken),
        "current" => charger.SetChargingCurrentLimitAsync(10, cancellationToken),
        "lock" => charger.LockAsync(cancellationToken),
        "unlock" => charger.UnlockAsync(cancellationToken),
        "price" => charger.SetEnergyPriceAsync(0.3m, cancellationToken),
        "icp" => charger.SetIcpMaxCurrentAsync(16, cancellationToken),
        "ecosmart" => charger.SetEcoSmartAsync(WallboxEcoSmartMode.FullSolar, cancellationToken),
        "reboot" => charger.RebootAsync(cancellationToken),
        "firmware" => charger.UpdateFirmwareAsync(cancellationToken),
        "toggle-port" => charger.ToggleChargePortLockAsync(cancellationToken),
        "lock-port" => charger.LockChargePortAsync(cancellationToken),
        "unlock-port" => charger.UnlockChargePortAsync(cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null)
    };
}
