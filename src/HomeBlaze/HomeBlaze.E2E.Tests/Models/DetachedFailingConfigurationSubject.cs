using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.E2E.Tests.Models;

/// <summary>
/// A subject that cannot apply its configuration. Its constructor takes a service, so it is detached until it is stored.
/// </summary>
[InterceptorSubject]
public partial class DetachedFailingConfigurationSubject : IConfigurable
{
    private readonly ILogger<DetachedFailingConfigurationSubject> _logger;

    public DetachedFailingConfigurationSubject(ILogger<DetachedFailingConfigurationSubject> logger)
    {
        _logger = logger;
    }

    [Configuration]
    public partial string? Label { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        _logger.LogWarning("The configuration of a detached subject was applied.");
        throw new InvalidOperationException("The configuration cannot be applied.");
    }
}
