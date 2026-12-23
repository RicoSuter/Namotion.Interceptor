using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Recorder;

namespace HomeBlaze.Host.Services.Tests.Navigation;

/// <summary>
/// Records the property reads of the current thread, and passes each to <paramref name="onRead"/> unless it is null.
/// </summary>
internal sealed class RecordingTarget(Action<PropertyReference>? onRead = null) : IReadPropertyRecorderTarget
{
    public List<PropertyReference> Reads { get; } = [];

    public void OnRead(PropertyReference property)
    {
        Reads.Add(property);
        onRead?.Invoke(property);
    }
}
