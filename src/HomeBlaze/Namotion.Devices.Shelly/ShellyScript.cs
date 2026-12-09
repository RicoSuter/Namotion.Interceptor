using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.Devices.Shelly.Scripts;

namespace Namotion.Devices.Shelly;

/// <summary>
/// A script that HomeBlaze manages on a Shelly device.
/// </summary>
[InterceptorSubject]
public partial class ShellyScript :
    ITitleProvider,
    IIconProvider
{
    private readonly string _title;

    [State(IsDiscrete = true)]
    public partial ShellyScriptState State { get; internal set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    /// <summary>Gets the script id on the device, set only by a successful synchronization.</summary>
    [State(Position = 400)]
    public partial int? ScriptId { get; internal set; }

    public string? Title => _title;

    [Derived]
    public string IconName => "Code";

    [Derived]
    public string? IconColor => State switch
    {
        ShellyScriptState.Running => "Success",
        ShellyScriptState.Stopped => "Warning",
        ShellyScriptState.Failed => "Error",
        ShellyScriptState.Unsupported => "Warning",
        _ => null
    };

    public ShellyScript(string title)
    {
        _title = title;
        State = ShellyScriptState.Pending;
        StatusMessage = null;
        ScriptId = null;
    }

    internal void ApplySyncResult(ShellyScriptSyncResult result)
    {
        State = result.State;
        ScriptId = result.ScriptId;
        StatusMessage = result.Message;
    }

    internal void ApplySyncFailure(string message)
    {
        State = ShellyScriptState.Failed;
        ScriptId = null;
        StatusMessage = message;
    }

    /// <summary>
    /// Applies a script:N status; ignored unless the last synchronization succeeded, so a sync error stays visible.
    /// </summary>
    internal void ApplyStatus(bool? isRunning, string[]? errors, bool isPartialUpdate)
    {
        if (State is not (ShellyScriptState.Running or ShellyScriptState.Stopped))
            return;

        if (isRunning != null)
            State = isRunning.Value ? ShellyScriptState.Running : ShellyScriptState.Stopped;

        if (errors != null || !isPartialUpdate)
            StatusMessage = errors is { Length: > 0 } ? string.Join(", ", errors) : null;
    }

    internal void MarkMissing()
    {
        ApplySyncFailure("Script missing on the device");
    }

    internal void Reset()
    {
        State = ShellyScriptState.Pending;
        ScriptId = null;
        StatusMessage = null;
    }
}
