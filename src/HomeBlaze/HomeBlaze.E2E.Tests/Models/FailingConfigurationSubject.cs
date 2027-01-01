using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.E2E.Tests.Models;

/// <summary>
/// A subject that cannot apply its configuration. It has a context constructor, so it is attached when it is created.
/// </summary>
[InterceptorSubject]
public partial class FailingConfigurationSubject : IConfigurable
{
    [Configuration]
    public partial string? Label { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The configuration cannot be applied.");
}
