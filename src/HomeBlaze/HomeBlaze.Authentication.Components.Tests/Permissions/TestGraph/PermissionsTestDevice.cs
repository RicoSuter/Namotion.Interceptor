using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Components.Tests.Permissions.TestGraph;

/// <summary>A device with two state values, a configuration value and an operation.</summary>
[InterceptorSubject]
public partial class PermissionsTestDevice
{
    [State]
    public partial double Temperature { get; set; }

    [State]
    public partial string? Name { get; set; }

    [Configuration]
    public partial string? Host { get; set; }

    [Operation]
    public Task ResetAsync() => Task.CompletedTask;
}
