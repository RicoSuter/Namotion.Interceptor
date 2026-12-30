using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>The root of the paths of a tile.</summary>
[InterceptorSubject]
public partial class TestHome
{
    [State]
    public partial TestCamera? Camera { get; set; }

    [State]
    public partial TestImageProvider? Doorbell { get; set; }

    [State]
    public partial TestHome? Garage { get; set; }

    [State]
    public TestHome Broken => throw new InvalidOperationException("The property cannot be read.");

    [State]
    public partial IInterceptorSubject? Video { get; set; }

    [State]
    public partial Dictionary<string, IInterceptorSubject>? Rooms { get; set; }
}
