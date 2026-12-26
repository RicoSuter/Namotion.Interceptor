using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>Holds two of them in separate properties, so one can leave while the other stays.</summary>
[InterceptorSubject]
public partial class ValueEqualityContainer
{
    public partial ValueEqualityHostedSubject? First { get; set; }

    public partial ValueEqualityHostedSubject? Second { get; set; }
}
