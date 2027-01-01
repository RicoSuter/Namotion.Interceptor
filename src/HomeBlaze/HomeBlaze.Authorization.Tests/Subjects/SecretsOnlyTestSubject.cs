using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>
/// A subject whose only declared member is a secret; besides it, the subject has only the configuration attribute of the
/// secret.
/// </summary>
[InterceptorSubject]
public partial class SecretsOnlyTestSubject
{
    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }
}
