using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>A subject that holds a camera, to attach it to a context and to remove it.</summary>
[InterceptorSubject]
public partial class TestHome
{
    public partial RtspCamera? Camera { get; set; }
}
