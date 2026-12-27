using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A hosted lifecycle subject that dependency injection can construct, recording as <c>"p"</c>.
/// </summary>
[InterceptorSubject]
public partial class RecordingLifecycleSubject : RecordingLifecycleService
{
    public RecordingLifecycleSubject(LifecycleRecorder recorder)
        : base("p", recorder)
    {
    }
}
