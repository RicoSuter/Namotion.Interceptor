namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// The outcome of synchronizing one managed script; <see cref="ScriptId"/> is set only when the script exists and runs.
/// </summary>
internal readonly record struct ShellyScriptSyncResult(ShellyScriptState State, int? ScriptId, string? Message);
