using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A subject that is a hosted lifecycle service, so entering and leaving the graph starts and stops it.
/// </summary>
[InterceptorSubject]
public partial class PersonWithLifecycleService : RecordingLifecycleService
{
    public PersonWithLifecycleService(string name, LifecycleRecorder recorder)
        : base(name, recorder)
    {
    }

    public partial PersonWithLifecycleService? Child { get; set; }
}
