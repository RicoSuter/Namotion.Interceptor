using System.Globalization;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notifications;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Tests.Testing.Control;

/// <summary>
/// A house with the real control of an energy manager in a closed loop: a grid meter at <c>/Grid/Meter/Power</c>, and chargers behind a cloud that are
/// polled every 90 s. Time passes in steps of 30 s, and the manager runs a step in each of them.
/// </summary>
internal sealed class ControlledHouse : IAsyncDisposable
{
    public const decimal HousePower = 400m;

    private readonly EnergyTestHost _host = new(recordedDays: 0);
    private readonly PolledDevice _grid = new();
    private readonly List<(DateTimeOffset Time, string Charger, string Command)> _commands = [];
    private readonly Dictionary<string, TaskCompletionSource> _turns = [];
    private readonly Dictionary<string, int> _waiting = [];
    private readonly Dictionary<string, string> _paths = [];
    private readonly Lock _lock = new();
    private ManagerRegistry _registry;
    private int _step;
    private volatile int _steppingThread;

    /// <param name="chargers">The names of the chargers. Each is at <c>/Name</c> and a load with this name.</param>
    public ControlledHouse(params string[] chargers)
    {
        _registry = CreateRegistry();
        Chargers = chargers.DefaultIfEmpty("Car").ToDictionary(name => name, _ => new SteerableCharger(_host.Time));
        Write(() =>
        {
            _host.Add("Grid", _grid);
            foreach (var (name, charger) in Chargers)
            {
                charger.Sent = command => AddCommand(name, command);
                charger.Identifying = () => WaitForTurn(name);
                _host.Add(name, charger);
            }
        });

        Manager = AddManager(EnergyTestHost.ManagerName);
        foreach (var name in Chargers.Keys)
        {
            SetLoad(name);
        }

        Manager.Mode = EnergyManagerMode.Active;
        Manager.IsEnabled = true;
        Loop = CreateLoop(Manager);
        PollGrid();
    }

    public EnergyTestHost Host => _host;

    public TestDataDirectory Data { get; } = new();

    public IReadOnlyDictionary<string, SteerableCharger> Chargers { get; }

    public SteerableCharger Charger => Chargers.Values.First();

    public EnergyManager Manager { get; }

    public ChargerLoad Load => GetLoad(Chargers.Keys.First());

    public PolledDevice Grid => _grid;

    /// <summary>The control that runs in every step.</summary>
    public ControlLoop Loop { get; set; }

    /// <summary>The control of another manager that runs in every step as well, or null.</summary>
    public ControlLoop? OtherLoop { get; set; }

    /// <summary>Whether the other manager makes its steps before this one.</summary>
    public bool IsOtherFirst { get; set; }

    public ManagerRegistry Registry => _registry;

    public List<ControlEvent> Events { get; } = [];

    /// <summary>Takes the events of the manager, or null.</summary>
    public ManagerNotifications? Notifications { get; set; }

    /// <summary>The production of the PV in W.</summary>
    public decimal Production { get; set; }

    /// <summary>What other devices draw in W.</summary>
    public Func<decimal> OtherPower { get; set; } = () => 0m;

    /// <summary>Whether the grid meter answers.</summary>
    public bool IsGridReachable { get; set; } = true;

    /// <summary>Whether the grid meter always shows the same power.</summary>
    public bool IsGridFrozen { get; set; }

    /// <summary>Whether files can be written.</summary>
    public bool CanSave { get; set; } = true;

    /// <summary>Whether the manager runs. Without it, only the time and the devices go on.</summary>
    public bool IsRunning { get; set; } = true;

    /// <summary>Decides whether a poll shows the state of the last one again.</summary>
    public Func<string, bool> ShowsOldState { get; set; } = _ => false;

    /// <summary>Called after every step, with the time since the start.</summary>
    public Action? Stepped { get; set; }

    public DateTimeOffset Now => _host.Now;

    /// <summary>All commands that were sent.</summary>
    public IReadOnlyList<(DateTimeOffset Time, string Charger, string Command)> Commands => _commands;

    public ChargerLoad GetLoad(string name) => (ChargerLoad)Manager.Loads[name];

    /// <summary>Adds another manager for the same grid meter without loads, not started.</summary>
    public EnergyManager AddManager(string name)
    {
        var manager = _host.CreateManager();
        manager.Title = name;
        manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = "/Grid/Meter/Power" }], ResidualPower = 0m };
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter>();
        _host.Add(name, manager);
        return manager;
    }

    /// <summary>The manager of <see cref="OtherLoop"/>, or null.</summary>
    public EnergyManager? OtherManager { get; private set; }

    /// <summary>Adds a copy of the manager that only simulates, as from a copied configuration file, and runs it as well.</summary>
    public EnergyManager AddCopy()
    {
        OtherManager = AddManager("Copy");
        CopyLoads();
        OtherLoop = CreateLoop(OtherManager);
        return OtherManager;
    }

    /// <summary>Gives the copy the loads that the manager has now.</summary>
    public void CopyLoads()
    {
        OtherManager!.Circuits = Manager.Circuits.ToDictionary(
            circuit => circuit.Key,
            circuit => new CircuitConfiguration { MaximumCurrent = circuit.Value.MaximumCurrent, IsEnforcedByDevices = circuit.Value.IsEnforcedByDevices });
        OtherManager.Loads = Manager.Loads.ToDictionary(load => load.Key, load =>
        {
            var copy = new ChargerLoad();
            CopySettings((ChargerLoad)load.Value, copy);
            return (FlexibleLoadAdapter)copy;
        });
    }

    /// <summary>Removes a manager or charger from the graph.</summary>
    public void Remove(string name) => _host.Root.Children = _host.Root.Children.Where(child => child.Key != name).ToDictionary();

    /// <summary>The path of a charger, which its load only has after the next <see cref="SetLoad"/>.</summary>
    public string GetPath(string name) => _paths.GetValueOrDefault(name, $"/{name}");

    /// <summary>Gives a charger another path but keeps its name in the house.</summary>
    public void MoveCharger(string name, string newName)
    {
        Rename(GetPath(name)[1..], newName);
        _paths[name] = $"/{newName}";
    }

    /// <summary>Gives two chargers the paths of each other. Their loads still have the former ones.</summary>
    public void SwapChargers(string first, string second)
    {
        var (firstName, secondName) = (GetPath(first)[1..], GetPath(second)[1..]);
        MoveCharger(first, "Temporary");
        MoveCharger(second, firstName);
        MoveCharger(first, secondName);
    }

    /// <summary>Gives loads the present paths of their chargers in one change of the configuration.</summary>
    public void SetLoads(params string[] names)
    {
        var loads = new Dictionary<string, FlexibleLoadAdapter>(Manager.Loads);
        foreach (var name in names)
        {
            var load = new ChargerLoad();
            CopySettings(GetLoad(name), load);
            load.ChargerPath = GetPath(name);
            loads[name] = load;
        }

        Manager.Loads = loads;
    }

    /// <summary>Gives a manager or charger another path, as after its file was renamed.</summary>
    public void Rename(string name, string newName)
    {
        var subject = _host.Root.Children[name];
        Remove(name);
        _host.Add(newName, subject);
    }

    public ControlLoop CreateLoop(EnergyManager manager) => new(manager, _registry, Data.DataDirectory, _host.Logger, controlEvent =>
    {
        Events.Add(controlEvent);
        if (ReferenceEquals(manager, Manager))
        {
            Notifications?.Report(controlEvent);
        }
    });

    /// <summary>Replaces the load of a charger by a new one with the given changes, as a saved configuration does.</summary>
    public ChargerLoad SetLoad(string name, Action<ChargerLoad>? change = null)
    {
        var load = new ChargerLoad { ChargerPath = GetPath(name), ReportingDelay = TimeSpan.FromMinutes(2) };
        change?.Invoke(load);
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(Manager.Loads) { [name] = load };
        return load;
    }

    public void RemoveLoad(string name) =>
        Manager.Loads = Manager.Loads.Where(load => load.Key != name).ToDictionary(load => load.Key, load => load.Value);

    /// <summary>Puts all chargers on a cable that only the manager protects.</summary>
    public void SetCable(decimal current, bool isEnforcedByDevices = false)
    {
        Manager.Circuits = new Dictionary<string, CircuitConfiguration>
        {
            ["Cable"] = new() { MaximumCurrent = current, IsEnforcedByDevices = isEnforcedByDevices }
        };
        foreach (var load in Manager.Loads.Values)
        {
            load.Circuit = "Cable";
        }
    }

    /// <param name="minutes">How long.</param>
    /// <param name="waitsForCalls">Whether the calls to the devices end in the step in which they begin. Only not for a device that hangs.</param>
    public async Task RunAsync(double minutes, bool waitsForCalls = true)
    {
        for (var end = Now.AddMinutes(minutes); Now < end;)
        {
            await StepAsync(waitsForCalls);
        }
    }

    /// <summary>Runs until something is true, and fails when it takes too long.</summary>
    public async Task RunUntilAsync(Func<bool> condition, double maximumMinutes = 60)
    {
        for (var end = Now.AddMinutes(maximumMinutes); !condition();)
        {
            Assert.True(Now < end, $"Still not true after {maximumMinutes} min.\n{Describe()}");
            await StepAsync();
        }
    }

    public async Task StepAsync(bool waitsForCalls = true)
    {
        _host.Time.Advance(ControlLoop.Interval);
        _step++;
        PollGrid();
        var offset = 0;
        foreach (var (name, charger) in Chargers)
        {
            charger.RunDelayed();
            if ((_step + offset++) % 3 == 0)
            {
                charger.Poll(ShowsOldState(name));
            }
        }

        if (IsRunning)
        {
            await ControlAsync(waitsForCalls);
        }

        Stepped?.Invoke();
    }

    /// <summary>Runs a step of another manager and lets its calls end.</summary>
    public static async Task StepAsync(ControlLoop loop)
    {
        loop.Step();
        await Task.WhenAll(loop.Loads.Select(load => load.Controller.Completion)).WaitAsync(TestTimeouts.Default);
    }

    /// <summary>Runs a step of the manager and lets its calls end.</summary>
    public async Task ControlAsync(bool waitsForCalls = true)
    {
        var loads = Begin(RunSteps);
        await RunCallsAsync([.. loads.Where(load => waitsForCalls || load.DevicePath != "/Slow")]);
        if (Notifications is { } notifications)
        {
            notifications.CompleteStep();
            await notifications.Completion.WaitAsync(TestTimeouts.Default);
        }
    }

    // Lets no call do anything before its charger has its turn, so that the order is always the same.
    private T Begin<T>(Func<T> function)
    {
        foreach (var name in Chargers.Keys)
        {
            _turns[name] = new TaskCompletionSource();
        }

        _steppingThread = Environment.CurrentManagedThreadId;
        try
        {
            return function();
        }
        finally
        {
            _steppingThread = 0;
        }
    }

    // One charger after the other. Which one a call belongs to is only known once it asks for the number, because its load can still have another path. More than
    // the calls can wait: a manager that has stopped reads all chargers once more.
    private async Task RunCallsAsync(ManagedLoad[] loads)
    {
        foreach (var name in Chargers.Keys)
        {
            _turns[name].SetResult();
            await AsyncTestHelpers.WaitUntilAsync(() => CountRunning(loads) <= CountWaiting(), pollInterval: TimeSpan.Zero);
        }
    }

    private static int CountRunning(ManagedLoad[] loads) => loads.Count(load => !load.Controller.Completion.IsCompleted);

    private int CountWaiting()
    {
        lock (_lock)
        {
            return _turns.Where(turn => !turn.Value.Task.IsCompleted).Sum(turn => _waiting.GetValueOrDefault(turn.Key));
        }
    }

    private void WaitForTurn(string name)
    {
        if (Environment.CurrentManagedThreadId == _steppingThread || !_turns.TryGetValue(name, out var turn) || turn.Task.IsCompleted)
        {
            return;
        }

        AddWaiting(name, 1);
        Assert.True(turn.Task.Wait(TestTimeouts.Default), $"{name} never had its turn.");
        AddWaiting(name, -1);
    }

    private void AddWaiting(string name, int count)
    {
        lock (_lock)
        {
            _waiting[name] = _waiting.GetValueOrDefault(name) + count;
        }
    }

    private ManagedLoad[] RunSteps()
    {
        if (IsOtherFirst)
        {
            OtherLoop?.Step();
        }

        Loop.Step();
        if (!IsOtherFirst)
        {
            OtherLoop?.Step();
        }

        return [.. Loop.Loads, .. OtherLoop?.Loads ?? []];
    }

    /// <summary>Stops the manager as the host does, and starts a new one that only knows the files.</summary>
    public async Task RestartAsync()
    {
        await StopAsync();
        Start();
    }

    /// <summary>Stops the managers as the host does.</summary>
    public async Task StopAsync()
    {
        await StopAsync(Loop);
        if (OtherLoop is not null)
        {
            await StopAsync(OtherLoop);
        }

        IsRunning = false;
    }

    private async Task StopAsync(ControlLoop loop)
    {
        ManagedLoad[] loads = [.. loop.Loads];
        var stopping = Begin(() => loop.StopAsync(CancellationToken.None));
        await RunCallsAsync(loads);
        await stopping;
    }

    /// <summary>Starts the manager as after a crash. The chargers have not answered yet.</summary>
    public void Start()
    {
        foreach (var charger in Chargers.Values)
        {
            charger.Forget();
        }

        _registry = CreateRegistry();
        // New ones that know nothing from before.
        var loads = Manager.Loads;
        Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>();
        foreach (var (name, load) in loads)
        {
            SetLoad(name, next => CopySettings((ChargerLoad)load, next));
        }

        Loop = CreateLoop(Manager);
        OtherLoop = OtherManager is null ? null : CreateLoop(OtherManager);
        IsRunning = true;
    }

    /// <summary>Returns the commands since the last call, without their times.</summary>
    public string TakeCommands()
    {
        var commands = string.Join(", ", _commands.Select(command => command.Command));
        _commands.Clear();
        return commands;
    }

    public string Describe() => string.Join('\n', [
        .. _commands.TakeLast(40).Select(command => string.Create(CultureInfo.InvariantCulture, $"{command.Time:HH:mm:ss} {command.Charger}: {command.Command}")),
        $"{Now:HH:mm:ss} {Manager.Control}: {Manager.ControlMessage}",
        .. Manager.Loads.Select(load =>
            $"{load.Key}: {load.Value.Control}, {load.Value.RequestedPower} W, {load.Value.ControlReason}, {load.Value.ControlMessage}"),
        .. Chargers.Select(charger => $"{charger.Key}: {charger.Value.Situation}"),
        .. _host.Logger.Messages.Where(message => message.Level >= LogLevel.Warning).Select(message => message.Message).TakeLast(5)]);

    /// <summary>Remembers a command. Chargers are only asked at the same time while the manager stops.</summary>
    public void AddCommand(string charger, string command)
    {
        lock (_lock)
        {
            _commands.Add((_host.Now, charger, command));
        }
    }

    public void Write(Action change)
    {
        using (SubjectChangeContext.WithChangedTimestamp(Now))
        {
            change();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        Data.Dispose();
    }

    // Without flushing the disk, which no test can see.
    private ManagerRegistry CreateRegistry() => new()
    {
        WriteFile = (path, content) =>
        {
            if (!CanSave)
            {
                throw new IOException("No space left on device.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }
    };

    private static void CopySettings(ChargerLoad from, ChargerLoad to)
    {
        (to.ChargerPath, to.Mode, to.Priority, to.Circuit) = (from.ChargerPath, from.Mode, from.Priority, from.Circuit);
        (to.WhenDataMissing, to.ExternalChange, to.WhenNoSurplus) = (from.WhenDataMissing, from.ExternalChange, from.WhenNoSurplus);
        (to.MaximumCurrent, to.ReportingDelay, to.ReturnToOptimizeOnUnplug) = (from.MaximumCurrent, from.ReportingDelay, from.ReturnToOptimizeOnUnplug);
        to.Vehicles = from.Vehicles;
    }

    private void PollGrid() => Write(() =>
    {
        _grid.IsConnected = IsGridReachable;
        if (IsGridReachable)
        {
            // A real meter never shows exactly the same power for long.
            _grid.Meter.Power = IsGridFrozen ? _grid.Meter.Power : HousePower + OtherPower() + _step % 7 + Chargers.Values.Sum(charger => charger.Situation.Power) - Production;
            _grid.LastUpdated = Now;
        }
    });
}
