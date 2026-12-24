using System.Globalization;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Testing.Control;

/// <summary>
/// A house with two chargers behind a cloud on a cable that only the manager protects. Its sun, its owner, its devices, its configuration and its host do
/// anything at any time, about a hundred times a day. Now and then the serial number of a charger is mistyped for some minutes and the one of somebody else
/// answers, or the grid meter stands still.
/// A copy of the manager only simulates most of the time, and the wallboxes are renamed or swap their names.
/// </summary>
internal sealed class RandomHouseRun : IAsyncDisposable
{
    public const int CableCurrent = 20;

    private static readonly TimeSpan ReportingDelay = TimeSpan.FromMinutes(3);

    private readonly int _seed;
    private readonly UnreliableCloud _cloud;
    private readonly Random _random;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, OwnerOfCharger> _owners;
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, List<DateTimeOffset>> _commandTimes = [];
    private IReadOnlyDictionary<string, byte[]>? _filesAtCrash;
    private bool _isCrashing;
    private DateTimeOffset _startAt;
    private double _clouds = 1;
    private TimeSpan _overload;
    private TimeSpan _overloadSinceLoss;
    private readonly Dictionary<string, TimeSpan> _uncontrolledTimes = [];
    private readonly Dictionary<(EnergyManager Manager, string Charger), string> _loadNames = [];
    private readonly Dictionary<string, bool> _wasShownAgain = [];
    private readonly Dictionary<string, (string Number, DateTimeOffset Until)> _mistyped = [];
    private readonly Dictionary<string, TimeSpan> _waitingTimes = [];
    private readonly Queue<Dictionary<string, decimal>> _limits = new();
    private (string Charger, DateTimeOffset Until, decimal Power)? _outage;
    private TimeSpan _outageOverload;
    private DateTimeOffset _frozenUntil;
    private TimeSpan _falseAlarm;
    private bool _wasFrozenNoticed;
    private int _steps;
    private int _steered;

    public RandomHouseRun(int seed, UnreliableCloud cloud)
    {
        (_seed, _cloud, _random) = (seed, cloud, new Random(seed));
        House = new ControlledHouse("Left", "Right");
        House.SetCable(CableCurrent);
        House.AddCopy();
        House.IsOtherFirst = seed % 2 == 0;
        House.ShowsOldState = ShowsOldState;
        _owners = House.Chargers.ToDictionary(charger => charger.Key, _ => new OwnerOfCharger());
        foreach (var (name, charger) in House.Chargers)
        {
            _commandTimes[name] = [];
            charger.SerialNumber = $"{name} 1";
            House.GetLoad(name).ReportingDelay = ReportingDelay;
            charger.Lag = cloud.IsSlow ? TimeSpan.FromSeconds(90) : TimeSpan.Zero;
            charger.RefusesNeedlessResume = cloud.Refuses;

            // Each has its own, because both are asked at the same time while the host stops.
            var random = new Random(seed * 10 + name.Length);
            charger.Respond = _ => Respond(random);
            charger.Sent = command =>
            {
                lock (_lock)
                {
                    if (_filesAtCrash is null)
                    {
                        House.AddCommand(name, command);
                        OnSent(name, command);
                    }
                }
            };
        }
    }

    public ControlledHouse House { get; }

    /// <summary>The longest time in which the cars drew more than the cable carries although the manager could steer both chargers.</summary>
    public TimeSpan LongestOverload { get; private set; }

    /// <summary>The longest part of such a time without a command that got lost. Several can get lost in a row, and the manager only notices one after the other.</summary>
    public TimeSpan LongestOverloadWithoutLoss { get; private set; }

    /// <summary>How often a charger could not be reached for hours.</summary>
    public int OutageCount { get; private set; }

    /// <summary>
    /// The longest time in which the cars drew more than the cable carries during such an outage, although the manager could steer the other charger.
    /// </summary>
    public TimeSpan LongestOverloadInOutage { get; private set; }

    /// <summary>The longest time for which a car got no power although the manager steered it, and there was sun and room on the cable for it.</summary>
    public TimeSpan LongestWait { get; private set; }

    /// <summary>The longest time for which a car stayed paused after the control had ended, although its charger could be reached.</summary>
    public TimeSpan LongestPause { get; private set; }

    /// <summary>The most commands to one charger within an hour.</summary>
    public int MostCommandsPerHour { get; private set; }

    public int CommandCount { get; private set; }

    public int RestartCount { get; private set; }

    /// <summary>How often the chargers got the paths of each other.</summary>
    public int SwappedCount { get; private set; }

    /// <summary>How often a charger got another path.</summary>
    public int RenamedCount { get; private set; }

    /// <summary>How often another charger has answered.</summary>
    public int MistypedCount { get; private set; }

    /// <summary>How often the manager has noticed that the grid meter stands still.</summary>
    public int FrozenCount { get; private set; }

    /// <summary>The longest time for which the manager said so although the meter did not.</summary>
    public TimeSpan LongestFalseAlarm { get; private set; }

    /// <summary>The share of the time in which a charger was steered.</summary>
    public double SteeredShare => (double)_steered / Math.Max(1, _steps);

    /// <summary>The energy in Wh that the cars got.</summary>
    public decimal ChargedEnergy { get; private set; }

    /// <summary>Lets everything happen for some days.</summary>
    public async Task RunAsync(double days)
    {
        for (var end = House.Now.AddDays(days); House.Now < end;)
        {
            LetEverythingHappen();
            await StepAsync();
        }
    }

    /// <summary>Lets the devices answer again, ends the control in one of many ways and waits until everything can be given back.</summary>
    public async Task EndControlAsync()
    {
        (_isCrashing, _filesAtCrash, _outage) = (false, null, null);
        (House.IsGridReachable, House.IsGridFrozen) = (true, false);
        foreach (var name in _mistyped.Keys.ToArray())
        {
            CorrectNumber(name);
        }

        foreach (var charger in House.Chargers.Values)
        {
            charger.Respond = _ => CommandResult.Accepted;
            charger.IsReachable = true;
            charger.Situation = charger.Situation with { IsOffline = false, Status = VehicleChargerControlStatus.Available };
        }

        House.OtherManager!.Mode = EnergyManagerMode.Simulation;
        switch (_random.Next(6))
        {
            case 0:
                House.Manager.IsEnabled = false;
                break;
            case 1:
                House.Manager.Mode = EnergyManagerMode.Simulation;
                break;
            case 4:
                // Killed, and the next start only has the copy.
                House.Remove(EnergyTestHost.ManagerName);
                House.Start();
                (House.Loop, House.OtherLoop) = (House.CreateLoop(House.OtherManager), null);
                break;
            case 2 when House.IsRunning:
                await House.RestartAsync();
                House.Manager.IsEnabled = false;
                break;
            case 3:
                // As a file with an invalid setting.
                House.Manager.Site.GridMeters = [];
                break;
            default:
                House.RemoveLoad("Left");
                House.RemoveLoad("Right");
                break;
        }

        if (!House.IsRunning)
        {
            House.Start();
        }

        await House.RunAsync(90);
    }

    /// <summary>Finds what is not as the owners of the chargers have left it, and every command that was wrong.</summary>
    public IEnumerable<string> FindProblems()
    {
        foreach (var (name, charger) in House.Chargers)
        {
            // In mode Off, the car stays as it is. It can have another load since the host was down.
            var owner = _owners[name];
            var situation = charger.Situation;
            if (owner.Mode == FlexibleLoadMode.Off || FindLoad(House.Manager, name)?.Mode == FlexibleLoadMode.Off || IsOffAtCopy(name))
            {
                continue;
            }

            var text = $"Seed {_seed}, {name}: {situation}, {owner}";
            if (situation.IsPaused && !owner.HasPaused)
            {
                _problems.Add($"The car was left paused. {text}");
            }

            if (!owner.Currents.Contains(situation.Current))
            {
                _problems.Add($"The limit of the owner is not restored. {text}");
            }

            if (House.Data.GetDeviceFiles().Any(file => file.Contains(name, StringComparison.Ordinal)))
            {
                _problems.Add($"The state was not deleted. {text}");
            }
        }

        return _problems;
    }

    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"Seed {_seed}: {CommandCount} commands, at most {MostCommandsPerHour} per hour, paused {LongestPause}, overload {LongestOverload}, without loss {LongestOverloadWithoutLoss}, "
        + $"{RestartCount} restarts, {MistypedCount} mistyped, {RenamedCount} renamed, {SwappedCount} swapped, {FrozenCount} frozen, {OutageCount} outages, overload in one {LongestOverloadInOutage}, waited {LongestWait}, steered {SteeredShare:P0}, {ChargedEnergy / 1000m:0} kWh");

    public ValueTask DisposeAsync() => House.DisposeAsync();

    private async Task StepAsync()
    {
        var hour = House.Now.TimeOfDay.TotalHours;
        House.Production = (decimal)(Math.Max(0, Math.Sin((hour - 6) / 14 * Math.PI)) * 16_000 * _clouds);
        var wasRunning = House.IsRunning;
        await House.StepAsync();
        ChargeCars();
        CheckCable();
        CheckOutage();
        CheckWaitingCars();
        if (_filesAtCrash is { } files)
        {
            House.Data.Restore(files);
            foreach (var owner in _owners.Values)
            {
                owner.NoteUnseenCommand();
            }

            (_filesAtCrash, _isCrashing, House.IsRunning) = (null, false, false);
            _startAt = House.Now.AddMinutes(_random.Next(0, 3) * _random.Next(0, 60));
        }

        if (!House.IsRunning && House.Now >= _startAt)
        {
            RestartCount++;
            House.Start();
        }

        if (House.IsRunning)
        {
            FollowLoadNames();
        }

        CheckUncontrolledCars();
        CheckFrozenMeter();
        _steps += 2;
        _steered += House.IsRunning ? House.Manager.Loads.Values.Count(load => load.Control == LoadControlState.Steering) : 0;
        foreach (var (name, owner) in _owners)
        {
            var load = FindLoad(House.Manager, name);
            if (wasRunning && load is not null)
            {
                owner.Mode = load.Mode;
            }

            owner.FollowPause(House.Chargers[name].Situation.IsPaused, wasRunning && IsAvailable(House.Chargers[name]) && !_mistyped.ContainsKey(name));

            if (wasRunning && !_mistyped.ContainsKey(name) && load is not null)
            {
                // The next pause is another one. A resume can have got lost.
                owner.HasPaused &= House.Chargers[name].Situation.IsPaused;
                owner.Follow(House.Data.GetDeviceFiles().Any(file => file.Contains(name, StringComparison.Ordinal)), House.Chargers[name].Situation);
            }
        }
    }

    private void LetEverythingHappen()
    {
        if (_random.Next(20) == 0)
        {
            _clouds = _random.NextDouble() < 0.5 ? 1 : _random.NextDouble();
        }

        LetGridMeterFreeze();
        FollowOutage();
        foreach (var (name, charger) in House.Chargers)
        {
            if (_outage?.Charger == name)
            {
                continue;
            }

            if (IsMistyped(name, charger))
            {
                continue;
            }

            if (_random.Next(60) == 0)
            {
                DisturbCharger(_owners[name], charger);
            }

            if (_random.Next(40) == 0)
            {
                RecoverCharger(_owners[name], charger);
            }
        }

        if (House.IsRunning && _random.Next(100) == 0)
        {
            DisturbManager(_random.Next(2) == 0 ? "Left" : "Right");
        }

        if (House.IsRunning && _random.Next(30) == 0)
        {
            RecoverManager();
        }

        DisturbFiles();
    }

    // Corrected within 14 min. The owner of the other charger may have paused his car as well.
    private bool IsMistyped(string name, SteerableCharger charger)
    {
        if (_mistyped.TryGetValue(name, out var mistyped))
        {
            if (House.Now < mistyped.Until)
            {
                return true;
            }

            CorrectNumber(name);
            return false;
        }

        if (_steps < 100 || _random.Next(300) != 0)
        {
            return false;
        }

        MistypedCount++;
        _mistyped[name] = (charger.SerialNumber!, House.Now.AddMinutes(_random.Next(1, 15)));
        charger.Replace($"{name} {_random.Next(2, 5)}");
        charger.Situation = new ChargerSituation { Current = _random.Next(6, 17), IsPluggedIn = _random.Next(4) > 0, IsPaused = _random.Next(4) == 0 };
        return true;
    }

    private void CorrectNumber(string name)
    {
        House.Chargers[name].Replace(_mistyped[name].Number);
        _mistyped.Remove(name);
    }

    // Its car goes on as it is, and nobody changes anything at it.
    private void FollowOutage()
    {
        if (!House.IsRunning)
        {
            _limits.Clear();
        }

        _limits.Enqueue(House.Chargers.ToDictionary(charger => charger.Key, charger => GetPossiblePower(charger.Value)));
        if (_limits.Count > 20)
        {
            _limits.Dequeue();
        }

        if (_outage is { } outage)
        {
            if (House.Now >= outage.Until)
            {
                House.Chargers[outage.Charger].IsReachable = true;
                _outage = null;
            }
        }
        else if (_random.Next(700) == 0)
        {
            var name = _random.Next(2) == 0 ? "Left" : "Right";
            if (!_mistyped.ContainsKey(name) && IsShown(name))
            {
                OutageCount++;
                (House.Chargers[name].IsReachable, House.Chargers[name].ShowsZeroWhenUnreachable) = (false, OutageCount % 2 == _seed % 2);
                _outage = (name, House.Now.AddHours(_random.Next(1, 11)), _limits.Max(limits => limits[name]));
            }
        }
    }

    // Nobody can know what the owner has changed after the last reading.
    private bool IsShown(string name) =>
        House.Chargers[name] is { IsReachable: true } charger && _limits.Count == 20 && _limits.All(limits => limits[name] == _limits.Peek()[name])
        && charger.ChargingPower == charger.Situation.Power;

    private static decimal GetPossiblePower(SteerableCharger charger) =>
        charger.Situation is { IsPluggedIn: true, IsPaused: false } ? charger.Situation.Current * 690m : 0m;

    private void LetGridMeterFreeze()
    {
        if (House.Now >= _frozenUntil)
        {
            House.IsGridFrozen = false;
            if (_random.Next(400) == 0)
            {
                (House.IsGridFrozen, _frozenUntil) = (true, House.Now.AddMinutes(_random.Next(5, 120)));
            }
        }
    }

    private void DisturbCharger(OwnerOfCharger owner, SteerableCharger charger)
    {
        var situation = charger.Situation;
        switch (_random.Next(8))
        {
            case 0 or 1:
                owner.SetCurrent(_random.Next(6, 17));
                charger.Situation = situation with { Current = owner.Current };
                break;
            case 2 when situation.IsPluggedIn:
                owner.HasPaused = !situation.IsPaused;
                charger.Situation = situation with { IsPaused = !situation.IsPaused };
                break;
            case 3:
                owner.HasPaused = false;
                charger.Situation = situation with { IsPluggedIn = false, IsPaused = false };
                break;
            case 4:
                charger.Situation = situation with { Status = VehicleChargerControlStatus.Locked };
                break;
            case 5:
                charger.Situation = situation with { Status = VehicleChargerControlStatus.SelfControlled };
                break;
            case 6:
                charger.Situation = situation with { IsOffline = true };
                break;
            case 7:
                charger.IsReachable = false;
                break;
        }
    }

    private void RecoverCharger(OwnerOfCharger owner, SteerableCharger charger)
    {
        charger.IsReachable = true;
        charger.Situation = charger.Situation with { IsOffline = false, Status = VehicleChargerControlStatus.Available };
        if (!charger.Situation.IsPluggedIn)
        {
            owner.WantedEnergy = _random.Next(2, 60) * 1000m;
            charger.Situation = charger.Situation with { IsPluggedIn = true, WantsPower = true };
        }
    }

    private void DisturbManager(string name)
    {
        switch (_random.Next(10))
        {
            case 0:
                House.IsGridReachable = false;
                break;
            case 1:
                House.Manager.IsEnabled = false;
                break;
            case 2:
                House.Manager.Mode = EnergyManagerMode.Simulation;
                break;
            case 3:
                House.RemoveLoad(name);
                break;
            case 4 or 5:
                ConfigureLoad(name);
                break;
            case 6 or 7:
                _isCrashing = true;
                break;
            case 8:
                // An invalid setting.
                House.Manager.Circuits["Cable"].MaximumCurrent = -1m;
                break;
            case 9:
                // The host is stopped properly.
                _isCrashing = false;
                House.StopAsync().GetAwaiter().GetResult();
                _startAt = House.Now.AddMinutes(_random.Next(0, 30));
                break;
        }
    }

    private void DisturbFiles()
    {
        if (_random.Next(100) == 0)
        {
            DisturbCopy();
        }

        if (_random.Next(300) == 0)
        {
            RenameCharger(_random.Next(2) == 0 ? "Left" : "Right");
        }

        if (_random.Next(400) == 0)
        {
            SwapChargers();
        }
    }

    // It takes over when it is active and the manager is not.
    private void DisturbCopy()
    {
        var copy = House.OtherManager!;
        (copy.Mode, copy.IsEnabled) = (_random.Next(4) == 0 ? EnergyManagerMode.Active : EnergyManagerMode.Simulation, _random.Next(2) == 0);
        House.CopyLoads();
        foreach (var load in copy.Loads.Values.Where(_ => _random.Next(3) == 0))
        {
            load.Mode = (FlexibleLoadMode)_random.Next(4);
        }
    }

    // Every second time, the load still has the old path, until it is configured again.
    private void RenameCharger(string name)
    {
        RenamedCount++;
        House.MoveCharger(name, $"{name}{RenamedCount}");
        if (House.Manager.Loads.ContainsKey(name) && _random.Next(2) == 0)
        {
            ((ChargerLoad)House.Manager.Loads[name]).ChargerPath = House.GetPath(name);
        }
    }

    // The loads follow at once every second time, as with a rename.
    private void SwapChargers()
    {
        SwappedCount++;
        House.SwapChargers("Left", "Right");
        if (House.Manager.Loads.Count == 2 && _random.Next(2) == 0)
        {
            House.SetLoads("Left", "Right");
        }
    }

    // The one that leads to a wallbox, whatever its name is, or the one that has steered it last and whose path leads nowhere.
    private ChargerLoad? FindLoad(EnergyManager manager, string name)
    {
        var loads = manager.Loads.Values.OfType<ChargerLoad>();
        var named = manager.Loads.GetValueOrDefault(_loadNames.GetValueOrDefault((manager, name), name)) as ChargerLoad;
        return loads.FirstOrDefault(load => load.ChargerPath == House.GetPath(name))
            ?? (named is not null && House.Chargers.Keys.All(other => House.GetPath(other) != named.ChargerPath) ? named : null);
    }

    private void FollowLoadNames()
    {
        foreach (var manager in new[] { House.Manager, House.OtherManager! }.Where(manager => manager.Control is ControlState.Active or ControlState.DataMissing))
        {
            foreach (var (loadName, load) in manager.Loads)
            {
                if (House.Chargers.Keys.FirstOrDefault(name => House.GetPath(name) == ((ChargerLoad)load).ChargerPath) is { } name)
                {
                    _loadNames[(manager, name)] = loadName;
                }
            }
        }
    }

    private bool IsOffAtCopy(string name) => FindLoad(House.OtherManager!, name)?.Mode == FlexibleLoadMode.Off;

    private void RecoverManager()
    {
        House.IsGridReachable = true;
        (House.Manager.IsEnabled, House.Manager.Mode) = (true, EnergyManagerMode.Active);
        House.Manager.Circuits["Cable"].MaximumCurrent = CableCurrent;
        foreach (var name in House.Chargers.Keys.Where(name => House.Manager.Loads.GetValueOrDefault(name) is not ChargerLoad load || load.ChargerPath != House.GetPath(name)).ToArray())
        {
            ConfigureLoad(name);
        }
    }

    private void ConfigureLoad(string name) => House.SetLoad(name, load =>
    {
        load.ReportingDelay = ReportingDelay;
        load.Circuit = "Cable";
        load.Priority = _random.Next(1, 3);
        load.Mode = _random.Next(8) switch
        {
            0 => FlexibleLoadMode.Off,
            1 => FlexibleLoadMode.Normal,
            2 => FlexibleLoadMode.Fast,
            _ => FlexibleLoadMode.Optimize
        };
        load.WhenDataMissing = (WhenDataMissing)_random.Next(3);
        load.ExternalChange = (ExternalChange)_random.Next(3);
        load.WhenNoSurplus = (Energy.Allocation.Inputs.WhenNoSurplus)_random.Next(2);
    });

    private CommandResult Respond(Random random)
    {
        if (_filesAtCrash is not null)
        {
            // Nothing is sent anymore in the rest of this step, because the host is gone.
            return CommandResult.Failed;
        }

        if (_isCrashing && random.Next(2) == 0)
        {
            // Between saving and sending.
            Crash();
            return CommandResult.Failed;
        }

        if (!_cloud.Loses || random.Next(4) > 0)
        {
            return CommandResult.Accepted;
        }

        _overloadSinceLoss = TimeSpan.Zero;
        return (CommandResult)random.Next(1, 4);
    }

    private void OnSent(string name, string command)
    {
        if (_isCrashing)
        {
            // Between sending and the next saving.
            Crash();
        }

        if (_mistyped.ContainsKey(name))
        {
            _problems.Add($"Seed {_seed}: {command} was sent to the charger of somebody else.");
            return;
        }

        var owner = _owners[name];
        if (command is not ("Pause" or "Resume") && int.Parse(command.Split(' ')[0], CultureInfo.InvariantCulture) > owner.HighestCurrent)
        {
            _problems.Add($"Seed {_seed}: {command} is more than the owner of {name} has ever set.");
        }

        // A command that got lost is sent again, also after he has paused the car himself.
        if (owner.IsPauseUndone(command) && !_cloud.Loses && IsInModeNormal(name))
        {
            _problems.Add($"Seed {_seed}: The pause of the owner of {name} was undone in mode Normal.");
        }

        CommandCount++;
        var times = _commandTimes[name];
        times.Add(House.Now);
        times.RemoveAll(time => time <= House.Now.AddHours(-1));
        MostCommandsPerHour = Math.Max(MostCommandsPerHour, times.Count);
    }

    // Never twice in a row, because it is then older than the reporting delay.
    private bool ShowsOldState(string name)
    {
        if (!House.Chargers[name].IsReachable)
        {
            return false;
        }

        var showsOldState = _cloud.Repeats && !_wasShownAgain.GetValueOrDefault(name) && _random.Next(4) == 0;
        _wasShownAgain[name] = showsOldState;
        return showsOldState;
    }

    private void Crash()
    {
        _filesAtCrash ??= House.Data.TakeSnapshot();
        _isCrashing = false;
    }

    private void ChargeCars()
    {
        foreach (var (name, charger) in House.Chargers.Where(charger => !_mistyped.ContainsKey(charger.Key)))
        {
            var energy = charger.Situation.Power / 120m;
            ChargedEnergy += energy;
            _owners[name].WantedEnergy -= energy;
            if (_owners[name].WantedEnergy <= 0m && charger.Situation.WantsPower)
            {
                charger.Situation = charger.Situation with { WantsPower = false };
            }
        }
    }

    // Also in the middle of the days, no car stays paused for long after the control of its load has ended.
    private void CheckUncontrolledCars()
    {
        foreach (var (name, charger) in House.Chargers.Where(charger => !_mistyped.ContainsKey(charger.Key)))
        {
            var isControlled = !House.IsRunning || IsControlledBy(House.Manager, name) || IsControlledBy(House.OtherManager!, name);
            var isReachable = IsAvailable(charger);
            var isWantedByOwner = _owners[name] is { HasPaused: true } or { Mode: FlexibleLoadMode.Off } || IsOffAtCopy(name);
            var isLeftPaused = charger.Situation.IsPaused && !isControlled && isReachable && !isWantedByOwner;
            _uncontrolledTimes[name] = isLeftPaused ? _uncontrolledTimes.GetValueOrDefault(name) + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
            LongestPause = _uncontrolledTimes[name] > LongestPause ? _uncontrolledTimes[name] : LongestPause;
        }
    }

    private bool IsControlledBy(EnergyManager manager, string name) => manager.Control is ControlState.Active or ControlState.DataMissing
        && FindLoad(manager, name)?.Control is not (null or LoadControlState.NotControlled or LoadControlState.GivingBack);

    private bool IsInModeNormal(string name) => FindLoad(House.Manager, name)?.Mode == FlexibleLoadMode.Normal
        && House.OtherManager!.Control is ControlState.Off or ControlState.Error;

    private static bool IsAvailable(SteerableCharger charger) =>
        charger is { IsReachable: true, Situation: { IsOffline: false, Status: VehicleChargerControlStatus.Available } };

    private void CheckFrozenMeter()
    {
        var isNoticed = House.IsRunning && House.Manager.ControlMessage?.Contains("stand still", StringComparison.Ordinal) == true;
        FrozenCount += isNoticed && !_wasFrozenNoticed ? 1 : 0;
        _wasFrozenNoticed = isNoticed;
        _falseAlarm = isNoticed && !House.IsGridFrozen ? _falseAlarm + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        LongestFalseAlarm = _falseAlarm > LongestFalseAlarm ? _falseAlarm : LongestFalseAlarm;
    }

    private void CheckOutage()
    {
        var current = House.Chargers.Values.Sum(charger => charger.Situation.Power) / 690m;
        var isOverload = _outage is { } outage && current > CableCurrent && House.Manager.Loads.Values.Any(IsLoadOf(outage.Charger)) && House.Chargers.All(charger => charger.Key == outage.Charger || IsSteered(charger.Key));
        _outageOverload = isOverload ? _outageOverload + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        LongestOverloadInOutage = _outageOverload > LongestOverloadInOutage ? _outageOverload : LongestOverloadInOutage;
    }

    // The manager knows nothing about a wallbox without a load, or whose load still has its former path.
    private Func<FlexibleLoadAdapter, bool> IsLoadOf(string name) => load => ((ChargerLoad)load).ChargerPath == House.GetPath(name);

    private void CheckWaitingCars()
    {
        foreach (var name in House.Chargers.Keys)
        {
            _waitingTimes[name] = IsWaitingWithSunAndRoom(name) ? _waitingTimes.GetValueOrDefault(name) + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
            LongestWait = _waitingTimes[name] > LongestWait ? _waitingTimes[name] : LongestWait;
        }
    }

    private bool IsWaitingWithSunAndRoom(string name)
    {
        if (!IsSteered(name) || FindLoad(House.Manager, name)?.Mode != FlexibleLoadMode.Optimize || House.Manager.Control != ControlState.Active
            || House.Chargers[name].Situation is not { IsPluggedIn: true, WantsPower: true, Power: 0m })
        {
            return false;
        }

        // Another one that is steered makes room. One that cannot be reached can still draw what it was allowed to last.
        var others = House.Chargers.Where(charger => charger.Key != name).ToArray();
        var surplus = House.Production - ControlledHouse.HousePower - others.Sum(other => other.Value.Situation.Power);
        var reserved = others.Where(other => !IsSteered(other.Key)).Sum(other => GetReservedPower(other.Key));
        return surplus >= 8 * 690m && reserved <= (CableCurrent - 7) * 690m;
    }

    private decimal GetReservedPower(string name)
    {
        // In mode Normal, a car keeps its room also while it draws nothing.
        if (FindLoad(House.Manager, name)?.Mode == FlexibleLoadMode.Normal)
        {
            return CableCurrent * 690m;
        }

        return _outage is { } outage && outage.Charger == name ? outage.Power : GetPossiblePower(House.Chargers[name]);
    }

    private bool IsSteered(string name)
    {
        var isControlling = House.IsRunning && House.Manager.Control is ControlState.Active or ControlState.DataMissing;
        return isControlling && !_mistyped.ContainsKey(name) && IsAvailable(House.Chargers[name]) && FindLoad(House.Manager, name)?.Control is LoadControlState.Steering;
    }

    private void CheckCable()
    {
        var current = House.Chargers.Values.Sum(charger => charger.Situation.Power) / 690m;
        var isSteered = House.IsRunning && House.Manager.Control is ControlState.Active or ControlState.DataMissing
            && House.Chargers.All(charger => charger.Value is { IsReachable: true, Situation: { IsOffline: false, Status: VehicleChargerControlStatus.Available } }
                && FindLoad(House.Manager, charger.Key)?.Control is LoadControlState.Steering);
        var isOverload = current > CableCurrent && isSteered;
        _overload = isOverload ? _overload + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        _overloadSinceLoss = isOverload ? _overloadSinceLoss + TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        LongestOverload = _overload > LongestOverload ? _overload : LongestOverload;
        LongestOverloadWithoutLoss = _overloadSinceLoss > LongestOverloadWithoutLoss ? _overloadSinceLoss : LongestOverloadWithoutLoss;
    }
}
