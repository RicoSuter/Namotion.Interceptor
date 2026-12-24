using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A load with a <see cref="SteerableCharger"/> at <c>/Car</c>, and the changes as a manager saves them.
/// </summary>
internal sealed class SteeredCharger : IAsyncDisposable
{
    // 1 A on three phases.
    public const decimal Step = 690m;

    private readonly EnergyTestHost _host = new();

    /// <param name="reportingDelay">The setting of the load. By default, each reading after a command shows its result.</param>
    public SteeredCharger(TimeSpan reportingDelay = default)
    {
        Charger = new SteerableCharger(_host.Time);
        Settings = new ChargerLoad { ChargerPath = "/Car", ReportingDelay = reportingDelay };
        _host.Add("Car", Charger);
        Manager = _host.CreateManager();
        Restart();
        _host.Add(EnergyTestHost.ManagerName, Manager);
    }

    public SteerableCharger Charger { get; }

    public ChargerLoad Settings { get; private set; }

    public EnergyManager Manager { get; }

    public ISteeredLoad Load => Settings.FindLoad();

    public LoadChanges Saved { get; set; } = LoadChanges.None;

    /// <summary>Called before and after changes are saved, with true after it.</summary>
    public Action<bool>? Saving { get; set; }

    public LoadControlStatus Status => Load.GetControlStatus(Saved);

    public DateTimeOffset Now => _host.Now;

    /// <summary>Reads the charger a second later and applies a setpoint.</summary>
    public async Task ApplyAsync(LoadSetpoint setpoint, CancellationToken cancellationToken = default)
    {
        await PollAsync();
        await ApplyWithoutReadingAsync(setpoint, cancellationToken);
    }

    public Task ApplyWithoutReadingAsync(LoadSetpoint setpoint, CancellationToken cancellationToken = default) =>
        Load.ApplyAsync(setpoint, Saved, SaveAsync, cancellationToken);

    /// <summary>Lets the load read the charger for the first time. With the next reading, it knows the current of the owner.</summary>
    public async Task TakeOverAsync()
    {
        await ChargeAsync(Charger.Situation.Current);
        Assert.Empty(Charger.Commands);
    }

    /// <summary>Asks for a current on three phases.</summary>
    public Task ChargeAsync(int amperes) => ApplyAsync(LoadSetpoint.OfPower(amperes * Step));

    /// <summary>Asks for a setpoint and returns the error that is expected.</summary>
    public Task<InvalidOperationException> FailAsync(LoadSetpoint setpoint) => Assert.ThrowsAnyAsync<InvalidOperationException>(() => ApplyAsync(setpoint));

    /// <summary>Reads the charger a second later.</summary>
    public async Task PollAsync()
    {
        await AdvanceAsync(TimeSpan.FromSeconds(1));
        Charger.Poll();
    }

    /// <summary>Returns the commands since the last call.</summary>
    public string TakeCommands()
    {
        var commands = string.Join(", ", Charger.Commands);
        Charger.Commands.Clear();
        return commands;
    }

    /// <summary>Replaces the load by a new one with the same settings that knows nothing from before.</summary>
    public void Restart()
    {
        Settings = new ChargerLoad { ChargerPath = Settings.ChargerPath, ReportingDelay = Settings.ReportingDelay, MaximumCurrent = Settings.MaximumCurrent };
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>();
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = Settings };
    }

    public Task AdvanceAsync(TimeSpan time) => _host.AdvanceWithoutManagerAsync(time);

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    private Task SaveAsync(LoadChanges changes, CancellationToken cancellationToken)
    {
        Saving?.Invoke(false);
        Saved = changes;
        Saving?.Invoke(true);
        return Task.CompletedTask;
    }
}
