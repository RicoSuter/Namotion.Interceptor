using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Installation.Tests.Testing;

/// <summary>
/// An installation under a root with its own circuit service, for the tests of clients and circuits.
/// </summary>
public abstract class InstallationClientTestBase
{
    protected InstallationClientTestBase()
    {
        Context = SubjectContextFactory.Create(new ServiceCollection());
        Root = new TestRoot(Context);
        Installation = HomeBlazeInstallationTests.CreateInstallation(HomeBlazeInstallationTests.CreateBuild(), clientCircuits: CircuitService);
        Root.Installation = Installation;
    }

    protected ClientCircuitService CircuitService { get; } = new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);

    protected IInterceptorSubjectContext Context { get; }

    protected TestRoot Root { get; }

    protected HomeBlazeInstallation Installation { get; }

    /// <summary>
    /// Opens a tab without a stored token and names its browser, which creates a named client keyed by the circuit id.
    /// </summary>
    protected async Task<(ClientCircuit OpenCircuit, HomeBlazeClient Client)> ConnectNamedAsync(
        string name, FakeClientCallbacks? callbacks = null, ClientRequestDetails? requestDetails = null)
    {
        var openCircuit = CircuitService.Connect(null, requestDetails ?? ClientRequestDetails.None, callbacks ?? new FakeClientCallbacks());
        await NameAsync(openCircuit, name);
        return (openCircuit, Installation.Clients[openCircuit.CircuitId]);
    }

    protected Task NameAsync(ClientCircuit openCircuit, string name) =>
        Installation.NameCircuitAsync(openCircuit.CircuitId, name, CancellationToken.None);

    /// <summary>
    /// Waits until the browser of the callbacks stored exactly one token and returns it.
    /// </summary>
    protected static async Task<string> WaitForStoredTokenAsync(FakeClientCallbacks callbacks)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        return callbacks.StoredTokens[0];
    }

    /// <summary>
    /// Starts the installation and waits until it runs, because its background work starts on the thread pool after
    /// StartAsync returned.
    /// </summary>
    protected async Task StartAndWaitUntilRunningAsync()
    {
        await Installation.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Installation.Status == ServiceStatus.Running, message: "The installation did not start");
    }
}
