using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Tests.Roles;

/// <summary>A principal that records the roles it held when its configuration was last applied.</summary>
[InterceptorSubject]
public partial class ApplyRecordingPrincipal : IPrincipal, IConfigurable
{
    public ApplyRecordingPrincipal()
    {
        Roles = [];
    }

    [Configuration]
    public partial string[] Roles { get; set; }

    /// <summary>The roles when the configuration was last applied, null before.</summary>
    public string[]? AppliedRoles { get; private set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        AppliedRoles = Roles;
        return Task.CompletedTask;
    }
}
