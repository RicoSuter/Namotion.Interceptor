using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Samples.Charging;
using HomeBlaze.Samples.History;
using HomeBlaze.Samples.Simulation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Samples;

/// <summary>
/// A simulated house with PV, a battery, a connection to the grid and chargers for cars, to try out what works with the energy of a house.
/// </summary>
/// <remarks>
/// It is always spring in the house, and its days repeat every two weeks, so it shows about the same numbers at any time of the year. At its start the
/// house has already lived the last two weeks. After a restart it lives its planned day again, without what was changed by hand, but its counters go on
/// from the last recorded values.
/// </remarks>
[Category("Samples")]
[Description("Simulated house with PV, battery, grid meter and vehicle chargers")]
[DisplayName("Simulated house")]
[SubjectIcon("House")]
[InterceptorSubject]
public partial class SimulatedHouse : BackgroundService, IConfigurable, IMonitoredService, ITitleProvider, IIconProvider, ILastUpdatedProvider
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SimulatedHouse> _logger;
    private readonly HouseRun _run;

    // Guards the simulated state together with the writes to the devices, which an update and an operation make.
    private readonly Lock _lock = new();

    /// <summary>
    /// Creates a house. The services come from dependency injection.
    /// </summary>
    /// <param name="timeProvider">The clock. Its local time zone is the one of the house.</param>
    /// <param name="logger">The logger.</param>
    public SimulatedHouse(TimeProvider timeProvider, ILogger<SimulatedHouse> logger)
    {
        _timeProvider = timeProvider;
        _logger = logger;
        _run = new HouseRun(this, timeProvider);

        Name = string.Empty;
        SpeedFactor = 1m;
        PeakPower = 10_000m;
        BatteryCapacity = 10m;
        MaximumBatteryPower = 5_000m;
        Persons = 4;
        Cloudiness = 0.4m;
        Chargers = new Dictionary<string, SimulatedCharger>();
        GridMeter = new SimulatedPowerMeter("Grid");
        ProductionMeter = new SimulatedPowerMeter("PV");
        HouseholdMeter = new SimulatedPowerMeter("Household");
        Battery = new SimulatedBattery();
        Status = ServiceStatus.Stopped;
    }

    /// <summary>
    /// The name of the house.
    /// </summary>
    [Configuration]
    public partial string Name { get; set; }

    /// <summary>
    /// How much faster than the clock the house lives from its start on, above 0 and at most 3600. With 60 a day takes 24 minutes. The values are
    /// still recorded with the time of the clock.
    /// </summary>
    [Configuration]
    public partial decimal SpeedFactor { get; set; }

    /// <summary>
    /// The peak power of the PV in W.
    /// </summary>
    [Configuration]
    public partial decimal PeakPower { get; set; }

    /// <summary>
    /// The usable energy in kWh of the full battery, 0 for a house without one.
    /// </summary>
    [Configuration]
    public partial decimal BatteryCapacity { get; set; }

    /// <summary>
    /// The most the battery charges and discharges with in W.
    /// </summary>
    [Configuration]
    public partial decimal MaximumBatteryPower { get; set; }

    /// <summary>
    /// The number of persons, who need energy in addition to the cars, from 0 to 20.
    /// </summary>
    [Configuration]
    public partial int Persons { get; set; }

    /// <summary>
    /// How cloudy the days are, from 0 for a clear sky to 1.
    /// </summary>
    [Configuration]
    public partial decimal Cloudiness { get; set; }

    /// <summary>
    /// The seed of the weather and the habits. The same seed gives the same days.
    /// </summary>
    [Configuration]
    public partial int Seed { get; set; }

    /// <summary>
    /// The most the common cable of the chargers carries per phase in A, from 6. The charging cars split it evenly. Null when they share none.
    /// </summary>
    [Configuration]
    public partial decimal? SharedCableCurrent { get; set; }

    /// <summary>
    /// Whether the house creates the sample history of <see cref="CreateSampleHistoryAsync"/> at every start.
    /// </summary>
    [Configuration]
    public partial bool IsSampleHistoryEnabled { get; set; }

    /// <summary>
    /// The chargers by name.
    /// </summary>
    [Configuration]
    [State(Position = 24)]
    public partial Dictionary<string, SimulatedCharger> Chargers { get; set; }

    /// <summary>
    /// The time in the house.
    /// </summary>
    [State("Time in the House", Position = 1, IsHistorized = false)]
    public partial DateTimeOffset? HouseTime { get; internal set; }

    /// <summary>
    /// Whether a cloud covers the sun that was started by hand.
    /// </summary>
    [State("Cloud", IsDiscrete = true, Position = 2)]
    public partial bool IsCloudy { get; internal set; }

    /// <summary>
    /// The meter at the connection to the grid, above 0 for what comes from the grid.
    /// </summary>
    [State("Grid", Position = 20)]
    public partial SimulatedPowerMeter GridMeter { get; internal set; }

    /// <summary>
    /// The meter of the PV, above 0 for what it produces.
    /// </summary>
    [State("PV", Position = 21)]
    public partial SimulatedPowerMeter ProductionMeter { get; internal set; }

    /// <summary>
    /// The battery.
    /// </summary>
    [State(Position = 22)]
    public partial SimulatedBattery Battery { get; internal set; }

    /// <summary>
    /// The meter of what the house needs without its chargers.
    /// </summary>
    [State("Household", Position = 23)]
    public partial SimulatedPowerMeter HouseholdMeter { get; internal set; }

    /// <summary>
    /// The values of the devices from before the recording began, null without them.
    /// </summary>
    [State("Sample History", Position = 25)]
    public partial SampleHistoryStore? SampleHistory { get; internal set; }

    /// <inheritdoc />
    [State(IsDiscrete = true, Position = 910)]
    public partial ServiceStatus Status { get; internal set; }

    /// <inheritdoc />
    [State(Position = 911)]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>
    /// When the values of all devices of the house were last updated, also those that stayed the same.
    /// </summary>
    [State(Position = 912, IsHistorized = false)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => Name;

    /// <inheritdoc />
    public string? IconName => "House";

    /// <inheritdoc />
    [Derived]
    public string? IconColor => Status switch
    {
        ServiceStatus.Running => "Success",
        ServiceStatus.Error => "Error",
        _ => null
    };

    [Derived]
    [PropertyAttribute(nameof(StartCloud), KnownAttributes.IsEnabled)]
    public bool StartCloud_IsEnabled => !IsCloudy;

    [Derived]
    [PropertyAttribute(nameof(EndCloud), KnownAttributes.IsEnabled)]
    public bool EndCloud_IsEnabled => IsCloudy;

    /// <summary>
    /// Covers the sun with a cloud until <see cref="EndCloud"/>. The PV produces a fifth of what it would without the cloud.
    /// </summary>
    [Operation(Title = "Start Cloud", Description = "Covers the sun until the cloud is ended", Icon = "Cloud", Position = 1)]
    public void StartCloud() => SetCloudy(true);

    /// <summary>
    /// Ends the cloud of <see cref="StartCloud"/>.
    /// </summary>
    [Operation(Title = "End Cloud", Icon = "WbSunny", Position = 2)]
    public void EndCloud() => SetCloudy(false);

    /// <summary>
    /// Fills the 14 days before the recording of the history began with the values that the devices of this house would have had. It replaces an
    /// earlier sample history and is lost with the next restart, unless <see cref="IsSampleHistoryEnabled"/> is set.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A history store has already recorded the last 30 days or has not opened yet, another simulated house has a sample history, or the house has no
    /// path or an invalid configuration.
    /// </exception>
    [Operation(
        Title = "Create Sample History", Description = "Fills the 14 days before the recording began with values of this house", Icon = "History", Position = 3)]
    public Task CreateSampleHistoryAsync(CancellationToken cancellationToken) => Task.Run(CreateSampleHistory, cancellationToken);

    private void CreateSampleHistory()
    {
        lock (_lock)
        {
            try
            {
                _run.CreateSampleHistory();
            }
            catch (ArgumentException exception)
            {
                throw new InvalidOperationException(exception.Message, exception);
            }

            if (Status == ServiceStatus.Running)
            {
                StatusMessage = null;
            }
        }
    }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            UpdateIfStarted();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Changes a charger at once.
    /// </summary>
    /// <param name="name">The name of the charger.</param>
    /// <param name="change">The change, which may throw.</param>
    /// <exception cref="InvalidOperationException">The house is not running.</exception>
    internal void ChangeCharger(string name, ChargerChange change)
    {
        lock (_lock)
        {
            UpdateIfStarted();
            if (Status != ServiceStatus.Running || !_run.TryChangeCharger(name, change))
            {
                throw new InvalidOperationException("The simulated house is not running.");
            }

            Update();
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Status = ServiceStatus.Starting;
        try
        {
            // Values that do not change for hours are recorded with their first change, so the stores must already record then.
            await _run.WaitForHistoryAsync(stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                lock (_lock)
                {
                    Update();
                }

                await Task.Delay(UpdateInterval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The house stops.
        }
        finally
        {
            lock (_lock)
            {
                Status = ServiceStatus.Stopped;
                StatusMessage = null;
            }
        }
    }

    // Must be called under the lock. While the house waits for history or is stopped, nothing but its own loop may start it.
    private void UpdateIfStarted()
    {
        if (Status is ServiceStatus.Running or ServiceStatus.Error)
        {
            Update();
        }
    }

    // Must be called under the lock.
    private void Update()
    {
        try
        {
            _run.Update();
            Status = ServiceStatus.Running;
            StatusMessage = _run.SampleHistoryMessage;
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    // Must be called under the lock. The next update tries it again, so the same error would fill the log.
    private void ReportError(Exception exception)
    {
        if (Status == ServiceStatus.Error && StatusMessage == exception.Message)
        {
            return;
        }

        if (exception is ArgumentException)
        {
            _logger.LogWarning("The configuration of the simulated house {Name} is invalid: {Message}", Name, exception.Message);
        }
        else
        {
            _logger.LogError(exception, "The simulated house {Name} could not update.", Name);
        }

        Status = ServiceStatus.Error;
        StatusMessage = exception.Message;
    }

    private void SetCloudy(bool isCloudy)
    {
        lock (_lock)
        {
            // Until now the sun was as before.
            UpdateIfStarted();
            IsCloudy = isCloudy;
            UpdateIfStarted();
        }
    }

    // A configuration file may hold an explicit null.
    partial void OnChargersChanging(ref Dictionary<string, SimulatedCharger> newValue, ref bool cancel)
    {
        newValue ??= new Dictionary<string, SimulatedCharger>();
        foreach (var (name, charger) in newValue)
        {
            charger?.Connect(new ChargerConnection(this, name));
        }
    }
}
