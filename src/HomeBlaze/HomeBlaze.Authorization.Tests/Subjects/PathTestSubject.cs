using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>
/// A subject with state, an attribute declared in C#, a child and a plain property, which the path providers tell apart.
/// </summary>
[InterceptorSubject]
public partial class PathTestSubject
{
    [State]
    public partial string? Name { get; set; }

    [State]
    public partial decimal Temperature { get; set; }

    [PropertyAttribute(nameof(Temperature), "Unit")]
    public partial string? Temperature_Unit { get; set; }

    public partial PathTestSubject? Child { get; set; }

    public partial string? Plain { get; set; }
}
