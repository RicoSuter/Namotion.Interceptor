using System.Text.Json.Serialization;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// What is needed after a crash to give a device back or to go on steering it.
/// </summary>
internal sealed record SavedLoad : DeviceRecord
{
    // Any text that no load can read. It proves that the device was steered, and a load then only switches it on.
    private const string UnreadableChanges = "unreadable";

    /// <summary>The canonical path of the manager that steers the device.</summary>
    public string? ManagerPath { get; init; }

    /// <summary>The name of the load in <see cref="EnergyManager.Loads"/>.</summary>
    public string? LoadName { get; init; }

    /// <summary>The longest time after which a change at the device is visible.</summary>
    public TimeSpan ReportingDelay { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>The <see cref="LoadChanges.Data"/>.</summary>
    public string Changes { get; init; } = string.Empty;

    /// <summary>The kind of the last setpoint that can have reached the device, or null without one.</summary>
    public LoadSetpointKind? SetpointKind { get; init; }

    /// <summary>The power of that setpoint in W.</summary>
    public decimal SetpointPower { get; init; }

    /// <summary>When it was sent.</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary>Whether the device stays off without control, as far as the configuration could be read last.</summary>
    public bool IsKeptOff { get; init; }

    /// <summary>
    /// Whether the load has changes that must be kept. The file is deleted when it has none.
    /// </summary>
    [JsonIgnore]
    public bool HasChanges => GetChanges() != LoadChanges.None;

    /// <summary>
    /// The changes for the load.
    /// </summary>
    public LoadChanges GetChanges() => Changes.Length > 0 ? new LoadChanges(Changes) : LoadChanges.None;

    /// <summary>
    /// Adds what was saved about the same device while its serial number was not known. What its owner has set stays as it was known before.
    /// </summary>
    public SavedLoad Add(SavedLoad later)
    {
        var changes = ChargerChanges.Add(GetChanges(), later.GetChanges()).Data;
        return later.SentAt > SentAt
            ? this with { Changes = changes, SetpointKind = later.SetpointKind, SetpointPower = later.SetpointPower, SentAt = later.SentAt }
            : this with { Changes = changes };
    }

    /// <summary>
    /// Creates what is known about a device that was steered but whose changes are lost or may belong to another device. Giving it back switches it on and
    /// leaves the rest as it is.
    /// </summary>
    public static SavedLoad CreateUnreadable(string key)
    {
        var (kind, serialNumber, devicePath) = DeviceIdentity.ParseKey(key);
        return new SavedLoad { DevicePath = devicePath, DeviceKind = kind, SerialNumber = serialNumber, Changes = UnreadableChanges };
    }
}
