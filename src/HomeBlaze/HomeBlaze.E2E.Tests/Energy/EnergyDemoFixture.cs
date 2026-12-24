using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Energy;
using HomeBlaze.Samples;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests.Energy;

/// <summary>
/// Runs the demo of the energy manager that ships with the application: a simulated house with two weeks of sample history, and the energy
/// manager of this house. Nothing in it is a real device. The demo is only there while the tests of a class run.
/// </summary>
public sealed class EnergyDemoFixture(PlaywrightFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private StoredSubject<SimulatedHouse>? _house;
    private StoredSubject<EnergyManager>? _manager;

    /// <summary>The house.</summary>
    public SimulatedHouse House => _house?.Subject ?? throw new InvalidOperationException("The demo is not running.");

    /// <summary>The energy manager.</summary>
    public EnergyManager Manager => _manager?.Subject ?? throw new InvalidOperationException("The demo is not running.");

    /// <summary>The path of the house.</summary>
    public string HousePath => _house?.Name ?? throw new InvalidOperationException("The demo is not running.");

    /// <summary>The path of the energy manager.</summary>
    public string ManagerPath => _manager?.Name ?? throw new InvalidOperationException("The demo is not running.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _house = await fixture.AddShippedDemoSubjectAsync<SimulatedHouse>("SimulatedHouse");
        await AsyncTestHelpers.WaitUntilAsync(
            () => _house.Subject.SampleHistory is not null, Timeout, message: "The simulated house did not create its sample history");

        _manager = await fixture.AddShippedDemoSubjectAsync<EnergyManager>("EnergyManager");
        await AsyncTestHelpers.WaitUntilAsync(
            () => _manager.Subject is { Comparison: not null, Progress: 1m, StatusMessage: null }, Timeout, message: "The energy manager did not simulate the sample history");
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_manager is not null)
        {
            await _manager.DisposeAsync();
        }

        if (_house is not null)
        {
            await _house.DisposeAsync();
        }
    }
}
