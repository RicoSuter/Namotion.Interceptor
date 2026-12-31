using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Serialization;

/// <summary>
/// A subject that is not configurable and whose constructor throws, so a test fails if it is ever created.
/// </summary>
[InterceptorSubject]
public partial class NonConfigurableThrowingSubject
{
    public NonConfigurableThrowingSubject()
    {
        throw new InvalidOperationException("A subject that is not configurable must not be created from JSON.");
    }
}
