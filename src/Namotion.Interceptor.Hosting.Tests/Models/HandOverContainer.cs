using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>Holds an instance and its replacement in separate properties, so both can be in the graph at once.</summary>
[InterceptorSubject]
public partial class HandOverContainer
{
    public partial HandOverSubject? Previous { get; set; }

    public partial HandOverSubject? Replacement { get; set; }
}
