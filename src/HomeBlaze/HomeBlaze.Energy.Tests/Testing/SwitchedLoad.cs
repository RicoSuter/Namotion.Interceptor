using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>A load of 2 kW that its owner has switched on.</summary>
internal sealed class SwitchedLoad : ISteeredLoad
{
    public bool IsReady => true;

    public bool IsAnswering => true;

    public decimal? FillLevel => null;

    public string? StatusReason => null;

    /// <summary>Called right before it is switched.</summary>
    internal Action? Switching { get; init; }

    /// <summary>Completes when the device answers.</summary>
    internal Task Answer { get; init; } = Task.CompletedTask;

    /// <summary>The token of the last call.</summary>
    internal CancellationToken CancellationToken { get; private set; }

    private bool IsOn { get; set; } = true;

    internal int SwitchCount { get; private set; }

    public LoadControlStatus GetControlStatus(LoadChanges changes) => new(
        new ContinuousPowerModel(2000m, 2000m, 1m, 1), IsSwitchedOffByOthers: false, IsLimitChangedByOthers: false, IsSwitchedOff: changes != LoadChanges.None && !IsOn);

    public async Task<bool> ApplyAsync(
        LoadSetpoint setpoint, LoadChanges changes, Func<LoadChanges, CancellationToken, Task> saveChangesAsync, CancellationToken cancellationToken)
    {
        CancellationToken = cancellationToken;
        await Answer;
        var isOn = setpoint.Kind != LoadSetpointKind.Off;
        if (setpoint.Kind != LoadSetpointKind.Normal && changes == LoadChanges.None)
        {
            await saveChangesAsync(new LoadChanges("was on"), cancellationToken);
        }

        Switching?.Invoke();
        var isChanged = IsOn != isOn;
        IsOn = isOn;
        SwitchCount += isChanged ? 1 : 0;
        if (setpoint.Kind == LoadSetpointKind.Normal)
        {
            await saveChangesAsync(LoadChanges.None, cancellationToken);
        }

        return isChanged;
    }

    public LoadPowerModel? GetOwnPowerModel(LoadChanges changes) => GetControlStatus(changes).PowerModel;
}
