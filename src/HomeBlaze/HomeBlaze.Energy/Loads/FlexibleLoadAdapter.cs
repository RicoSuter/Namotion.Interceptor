using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// A device whose consumption the energy manager can move to times with surplus. The kinds of loads derive from it.
/// </summary>
[InterceptorSubject]
public abstract partial class FlexibleLoadAdapter : IConfigurable
{
    // Enough for a device behind a cloud that is polled every 90 s and lets a command take effect up to 90 s late.
    private protected static readonly TimeSpan DefaultReportingDelay = TimeSpan.FromMinutes(3);

    // No property, because an intercepted one would attach the manager as a child of its own load.
    private EnergyManager? _manager;

    private protected FlexibleLoadAdapter()
    {
        Mode = FlexibleLoadMode.Optimize;
        Priority = 1;
        ControlNotices = [];
    }

    /// <summary>
    /// How the load takes part, <see cref="FlexibleLoadMode.Optimize"/> by default. A change counts in the simulation from its time on. For the time
    /// before the first recorded mode, the simulation uses that one, and the present one as long as none is recorded. A load that is controlled in mode
    /// <see cref="FlexibleLoadMode.Off"/> stays off when the control ends.
    /// </summary>
    [Configuration]
    public partial FlexibleLoadMode Mode { get; set; }

    /// <summary>
    /// The rank of the load, 1 by default. The lowest number gets surplus first, loads with the same number share it.
    /// </summary>
    [Configuration]
    public partial int Priority { get; set; }

    /// <summary>
    /// The name of the circuit in <see cref="EnergyManager.Circuits"/> that the load is connected to, or null.
    /// </summary>
    [Configuration]
    public partial string? Circuit { get; set; }

    /// <summary>
    /// The power in W that a running load may draw from the grid or the battery to stay at its minimum, 0 by default.
    /// </summary>
    [Configuration]
    public partial decimal Allowance { get; set; }

    /// <summary>
    /// What the load does while there is not enough surplus, off by default.
    /// </summary>
    [Configuration]
    public partial WhenNoSurplus WhenNoSurplus { get; set; }

    /// <summary>
    /// What the load does in mode <see cref="FlexibleLoadMode.Optimize"/> while the surplus or its own power is not known for some minutes,
    /// <see cref="Loads.WhenDataMissing.Normal"/> by default. Only used while the manager controls the load.
    /// </summary>
    [Configuration]
    public partial WhenDataMissing WhenDataMissing { get; set; }

    /// <summary>
    /// What happens after somebody else has switched off the load, <see cref="Loads.ExternalChange.RespectUntilNotReady"/> by default. Only used while the
    /// manager controls the load.
    /// </summary>
    [Configuration]
    public partial ExternalChange ExternalChange { get; set; }

    /// <summary>
    /// The settings that differ from <see cref="EnergyManager.Timing"/>, or null.
    /// </summary>
    [Configuration]
    public partial TimingConfiguration? Timing { get; set; }

    /// <summary>
    /// The power in W that the load would draw now with the manager, null before the first result.
    /// </summary>
    [State(Unit = StateUnit.Watt, IsEstimated = true, Position = 1)]
    [Category("Simulation")]
    public partial decimal? SimulatedPower { get; internal set; }

    /// <summary>
    /// Why the load would draw this power.
    /// </summary>
    [State(IsDiscrete = true, Position = 2)]
    [Category("Simulation")]
    public partial LoadReasonKind? SimulatedReason { get; internal set; }

    /// <summary>
    /// When the delay behind the reason ends, null for a reason without one.
    /// </summary>
    [State(Position = 3)]
    [Category("Simulation")]
    public partial DateTimeOffset? SimulatedReasonUntil { get; internal set; }

    /// <summary>
    /// The <see cref="Mode"/> for the history, which records no configuration. Null until history records, because it only notices changes after that.
    /// </summary>
    /// <remarks>The simulation uses the mode that was recorded for each time.</remarks>
    [State("Mode", IsDiscrete = true, Position = 10)]
    [Category("Control")]
    public partial FlexibleLoadMode? RecordedMode { get; internal set; }

    /// <summary>
    /// What the manager does with the device now, null before the manager has started.
    /// </summary>
    [State("Control", IsDiscrete = true, Position = 11, IsHistorized = false)]
    [Category("Control")]
    public partial LoadControlState? Control { get; internal set; }

    /// <summary>
    /// The <see cref="Control"/> for the history. Null until history records, because it only notices changes after that.
    /// </summary>
    /// <remarks>The simulation uses it to know when the device ran by itself although the manager was active.</remarks>
    [State("Recorded Control", IsDiscrete = true, Position = 16)]
    [Category("Control")]
    public partial LoadControlState? RecordedControl { get; internal set; }

    /// <summary>
    /// The power in W that the manager asks of the device, 0 for off. Null while the device runs by itself.
    /// </summary>
    [State("Requested Power", Unit = StateUnit.Watt, Position = 12)]
    [Category("Control")]
    public partial decimal? RequestedPower { get; internal set; }

    /// <summary>
    /// Why the manager asks for this power, null while the load is not controlled.
    /// </summary>
    [State("Control Reason", IsDiscrete = true, Position = 13)]
    [Category("Control")]
    public partial LoadReasonKind? ControlReason { get; internal set; }

    /// <summary>
    /// When the delay behind the <see cref="ControlReason"/> ends, null for a reason without one.
    /// </summary>
    [State("Control Reason Until", Position = 14)]
    [Category("Control")]
    public partial DateTimeOffset? ControlReasonUntil { get; internal set; }

    /// <summary>
    /// What the owner should know about the control of the load, such as a problem, or null.
    /// </summary>
    [State("Control Message", Position = 15)]
    [Category("Control")]
    public partial string? ControlMessage { get; internal set; }

    /// <summary>
    /// What <see cref="ControlMessage"/> contains, one by one for a page.
    /// </summary>
    /// <remarks>No state, because it says nothing new as text or in history.</remarks>
    public partial ControlNotice[] ControlNotices { get; internal set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <summary>
    /// Gets whether the device takes the commands that control needs, or null while it is missing.
    /// </summary>
    public abstract bool? CanBeControlled();

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Creates the simulated counterpart of the load with the settings that only its kind has.
    /// </summary>
    /// <param name="name">The name of the load in <see cref="EnergyManager.Loads"/>.</param>
    /// <param name="paths">Resolves the paths of the load.</param>
    /// <param name="voltage">The voltage of a phase in V.</param>
    /// <exception cref="EnergyConfigurationException">A setting is invalid.</exception>
    internal abstract SimulatedLoad CreateSimulatedLoad(string name, RecordedPaths paths, decimal voltage);

    /// <summary>
    /// Gets the load that takes setpoints, also while its device is missing. The settings of this entry apply to it.
    /// </summary>
    internal abstract ISteeredLoad FindLoad();

    /// <summary>
    /// Finds the device of the load, or null while it is missing or of another kind.
    /// </summary>
    internal abstract IInterceptorSubject? FindDevice();

    /// <summary>
    /// Whether a car is plugged in, or null when this is not known or the load has none.
    /// </summary>
    internal virtual bool? IsPluggedIn => null;

    /// <summary>
    /// Finds the measured power of the load.
    /// </summary>
    internal abstract LoadPowerSource FindPower();

    /// <summary>
    /// Takes what is not configuration from the instance that this one replaces.
    /// </summary>
    internal virtual void CopyStateFrom(FlexibleLoadAdapter other)
    {
        SimulatedPower = other.SimulatedPower;
        SimulatedReason = other.SimulatedReason;
        SimulatedReasonUntil = other.SimulatedReasonUntil;
        RecordedMode = other.RecordedMode;
        RecordedControl = other.RecordedControl;
        Control = other.Control;
        RequestedPower = other.RequestedPower;
        ControlReason = other.ControlReason;
        ControlReasonUntil = other.ControlReasonUntil;
        ControlMessage = other.ControlMessage;
        ControlNotices = other.ControlNotices;
    }

    /// <summary>
    /// Shows the present mode to the history, and every change of it from now on.
    /// </summary>
    internal void RecordMode()
    {
        FlexibleLoadMode mode;
        do
        {
            mode = Mode;
            RecordedMode = mode;
        }

        // It can have changed on another thread meanwhile, and then this value would be the last one.
        while (mode != Mode);
    }

    // Also without a saved configuration, for example by an automation.
    partial void OnModeChanged(FlexibleLoadMode newValue)
    {
        if (RecordedMode is not null)
        {
            RecordMode();
        }
    }

    /// <summary>
    /// Shows the present <see cref="Control"/> to the history, and every change of it once the mode is shown as well.
    /// </summary>
    internal void RecordControl()
    {
        LoadControlState? control;
        do
        {
            control = Control;
            RecordedControl = control;
        }

        // It can have changed on the thread of the control meanwhile, and then this value would be the last one.
        while (control != Control);
    }

    partial void OnControlChanged(LoadControlState? newValue)
    {
        if (RecordedMode is not null)
        {
            RecordControl();
        }
    }

    /// <summary>
    /// Lets the load find its device although it is not part of the manager, so that a device can be given back after its entry was removed.
    /// </summary>
    internal void BindTo(EnergyManager manager) => _manager = manager;

    /// <summary>
    /// Finds the manager of the load, or null without one.
    /// </summary>
    private protected EnergyManager? FindManager() => _manager ?? this.TryGetFirstParent<EnergyManager>();

    /// <summary>
    /// Finds a subject by its path, or null without one or when the load is not part of an energy manager.
    /// </summary>
    internal IInterceptorSubject? FindSubject(string? path) =>
        !string.IsNullOrWhiteSpace(path) && FindManager() is { } manager
            ? manager.PathResolver.ResolveSubject(path, PathStyle.Canonical, manager)
            : null;
}
