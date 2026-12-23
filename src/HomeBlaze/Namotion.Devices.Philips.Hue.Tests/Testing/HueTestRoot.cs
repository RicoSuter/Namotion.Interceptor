using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// The root that attaches a bridge to a context, as the application's storage does.
/// </summary>
[InterceptorSubject]
public partial class HueTestRoot
{
    public HueTestRoot()
    {
        Bridge = null;
    }

    public partial HueBridge? Bridge { get; set; }
}
