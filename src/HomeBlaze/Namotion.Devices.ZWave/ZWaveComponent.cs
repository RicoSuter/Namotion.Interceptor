using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// A capability of a <see cref="ZWaveDevice"/>: of one endpoint, or of the whole node for the battery, the tamper sensor
/// and the buttons. It keeps the node ID and endpoint index only, so it survives a reconnect of the stick.
/// </summary>
[InterceptorSubject]
public abstract partial class ZWaveComponent : ILastUpdatedProvider, IDisposable
{
    private protected ZWaveComponent(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
    {
        Device = device;
        Key = key;
        Source = source;
        LastUpdated = null;
    }

    /// <summary>Gets the index of the endpoint, 0 for the root device and for the components of the whole node.</summary>
    public int Endpoint => Key.Endpoint;

    /// <summary>Gets when a report last updated the component, or null before the first one.</summary>
    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    internal ZWaveDevice Device { get; }

    internal ZWaveComponentKey Key { get; }

    /// <summary>Gets the command class the component comes from; for a switch or dimmer it selects the API of its operations.</summary>
    internal ZWaveCommandClassId Source { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the resources of a component that has timers.</summary>
    protected virtual void Dispose(bool disposing)
    {
        // Only the timed components hold resources.
    }

    private protected static string FormatTitle(string name, int endpoint) => endpoint == 0 ? name : $"{name} {endpoint}";
}
