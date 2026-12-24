using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Circuits;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Setup;
using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Controls the loads of one energy manager, one step per interval. A step reads, decides and starts calls, and never waits for a device.
/// </summary>
/// <remarks>One call at a time, it is not thread-safe. The control ends with <see cref="StopAsync"/>, and another loop starts it again.</remarks>
internal sealed class ControlLoop
{
    /// <summary>
    /// The time between two steps.
    /// </summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    // Errors that go away by themselves must not switch the cars between two modes.
    private static readonly TimeSpan MaximumFailingTime = TimeSpan.FromMinutes(3);

    private readonly EnergyManager _manager;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Action<ControlEvent> _report;
    private readonly ManagedLoads _loads;
    private readonly ControlReadings _readings;
    private long? _failingSince;
    private bool _hasGivenUp;
    private string? _loggedError;
    private string? _loggedMessage;
    private bool _wasDataMissing;

    /// <summary>
    /// Creates the loop. It sends nothing before the first step.
    /// </summary>
    /// <param name="manager">The manager with the configuration, which shows the state.</param>
    /// <param name="registry">Which manager owns which device.</param>
    /// <param name="dataDirectory">Where the state is saved, or null without a data directory. Nothing is controlled then.</param>
    /// <param name="logger">The logger of the manager.</param>
    /// <param name="report">Takes what has happened.</param>
    public ControlLoop(EnergyManager manager, ManagerRegistry registry, string? dataDirectory, ILogger logger, Action<ControlEvent> report)
    {
        _manager = manager;
        _timeProvider = manager.TimeProvider;
        _logger = logger;
        _report = report;
        _loads = new ManagedLoads(manager, registry, dataDirectory, logger, report);
        _readings = new ControlReadings(manager);
    }

    /// <summary>
    /// Whether the loop has nothing to do until a setting changes or a device loses its manager. The warning about a circuit that only the manager protects
    /// follows the devices.
    /// </summary>
    public bool IsIdle => !_manager.IsControlSwitchedOn() && _loads.IsEmpty && !UnprotectedCircuits.HasAny(_manager);

    /// <summary>
    /// The devices that the manager owns.
    /// </summary>
    internal IReadOnlyCollection<ManagedLoad> Loads => _loads.All;

    /// <summary>
    /// Runs one step.
    /// </summary>
    public void Step()
    {
        var now = _timeProvider.GetUtcNow();
        ControlStatus status;
        try
        {
            _loads.CompleteCalls();
            status = ControlOrEnd(now);
            (_failingSince, _hasGivenUp, _loggedError) = (null, false, null);
        }
        catch (Exception exception)
        {
            status = HandleError(exception);
        }

        _loads.Act();
        Log(status);
        ControlPublisher.Publish(_manager, status, _loads);
        _loads.ReleaseUnused();
    }

    /// <summary>
    /// Gives all devices back at the same time, because the manager stops. What fails or is not shown by the device yet is left to the next start.
    /// </summary>
    /// <param name="cancellationToken">Ends the waiting.</param>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _loads.GiveBackNowAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Otherwise the next start would wait for this one.
            _loads.ReleaseAll();
            ControlPublisher.Publish(_manager, new ControlStatus(ControlState.Off), _loads);
        }
    }

    private ControlStatus ControlOrEnd(DateTimeOffset now)
    {
        try
        {
            return _manager.IsControlSwitchedOn() ? Control(now) : EndControl(new ControlStatus(ControlState.Off), now);
        }
        catch (Exception exception) when (IsKnown(exception))
        {
            return EndControl(ControlStatus.CreateFailed(_manager, exception), now);
        }
    }

    // A library can throw the same ones as the files of the manager, but then it is an error of its load.
    private static bool IsKnown(Exception exception) => exception is EnergyConfigurationException
        || (exception is IOException or UnauthorizedAccessException && LoadErrors.FindLoadName(exception) is null);

    private ControlStatus Control(DateTimeOffset now)
    {
        var setup = ControlSetupBuilder.Build(_manager, now);
        if (_loads.TryConfigure(setup) is { } conflict)
        {
            return EndControl(ControlStatus.Create(conflict), now);
        }

        _readings.Read(_manager.Site, _loads.All, now);
        ReturnToOptimize();
        if (_readings.IsMissing != _wasDataMissing)
        {
            _wasDataMissing = _readings.IsMissing;
            var kind = _wasDataMissing ? ControlEventKind.DataMissing : ControlEventKind.DataComplete;
            _report(new ControlEvent(kind, LoadName: null, now, _readings.Problem));
        }

        Decide(setup, now);
        return ControlStatus.Create(_manager, setup, _readings.IsMissing, _readings.Problem);
    }

    // Saving can take a while, and the mode counts without it.
    private void ReturnToOptimize()
    {
        foreach (var load in _loads.Configured)
        {
            if (load is { Session.WasUnpluggedInModeNormal: true, Setup.Settings: ChargerLoad { ReturnToOptimizeOnUnplug: true, Mode: FlexibleLoadMode.Normal } charger })
            {
                _ = ReturnToOptimizeAsync(charger);
            }
        }
    }

    private async Task ReturnToOptimizeAsync(ChargerLoad charger)
    {
        try
        {
            await charger.ReturnToOptimizeAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The mode of a load of the energy manager {Title} could not be saved.", _manager.Title);
        }
    }

    private void Decide(ControlSetup setup, DateTimeOffset now)
    {
        var loads = _loads.Configured.OrderBy(load => load.Setup!.Settings.Priority).ToArray();
        var inputs = loads.Select(load => LoadErrors.Run(
            load.Setup!.Name, () => load.CreateInput(now, _readings.IsMissing, _readings.IsUncertain))).ToImmutableArray();
        var surplus = _readings.Reading is { } reading
            ? SurplusCalculator.Calculate(reading, setup.Site, loads.Where((_, index) => inputs[index].FollowsSurplus).Sum(load => load.Reading!.CountedPower))

            // Nobody follows it then.
            : new SurplusResult(0m, BatteryRule.NoBattery);

        var circuits = CircuitGuard.AddExcess(setup.Circuits, loads.Select(load => (load.Circuit, load.Phases, load.CircuitUse.Excess)));
        var decisions = Allocator.Allocate(now, surplus, inputs, circuits);
        var waiting = CircuitGuard.FindWaiting(
            setup.Circuits, [.. loads.Select(load => load.CircuitUse.Load)], [.. decisions.Select((decision, index) => SetpointPower.Get(decision.Setpoint, inputs[index].PowerModel))]);
        for (var index = 0; index < loads.Length; index++)
        {
            loads[index].Decide(decisions[index], waiting[index], now);
        }
    }

    private ControlStatus EndControl(ControlStatus status, DateTimeOffset now)
    {
        _wasDataMissing = false;
        var problem = _loads.EndControl(forgetsFailures: true);
        foreach (var load in _loads.All)
        {
            try
            {
                _readings.ReadDevice(load, now);
            }
            catch (Exception exception)
            {
                // All devices are given back now, whatever one of them reports.
                _loads.LogUnreadable(load, exception);
            }
        }

        return status.AddStorageProblem(_manager, problem);
    }

    private ControlStatus HandleError(Exception exception)
    {
        var message = LoadErrors.FindLoadName(exception) is { } loadName
            ? $"Unexpected error of the load '{loadName}': {exception.Message}"
            : $"Unexpected error: {exception.Message}";
        if (_loggedError != message)
        {
            // The message alone is not enough to find the reason.
            _loggedError = message;
            _logger.LogError(exception, "The control of the energy manager {Title} has an unexpected error.", _manager.Title);
        }

        // Until then, the devices keep their last setpoints.
        _failingSince ??= _timeProvider.GetTimestamp();
        if (_timeProvider.GetElapsedTime(_failingSince.Value) < MaximumFailingTime && _manager.IsControlSwitchedOn())
        {
            return ControlStatus.CreateFailed(_manager, message, keepsSetpoints: true);
        }

        // Each step begins and fails again, which must not shorten the time until a device that fails gets its next call.
        _loads.EndControl(forgetsFailures: !_hasGivenUp);
        _hasGivenUp = true;
        return ControlStatus.CreateFailed(_manager, message, keepsSetpoints: false);
    }

    private void Log(ControlStatus status)
    {
        if (status.KeepsSetpoints)
        {
            return;
        }

        if (status.State == ControlState.Error && _loggedMessage != status.Message)
        {
            _logger.LogWarning("The energy manager {Title} controls nothing: {Message}", _manager.Title, status.Message);
            _report(new ControlEvent(ControlEventKind.ControlFailed, LoadName: null, _timeProvider.GetUtcNow(), status.Message));
        }

        _loggedMessage = status.State == ControlState.Error ? status.Message : null;
    }
}
