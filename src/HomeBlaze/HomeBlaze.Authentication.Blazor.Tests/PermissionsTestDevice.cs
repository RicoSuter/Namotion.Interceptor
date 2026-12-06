using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Blazor.Tests;

/// <summary>A device with two state values and an operation.</summary>
[InterceptorSubject]
public partial class PermissionsTestDevice
{
    [State]
    public partial double Temperature { get; set; }

    [State]
    public partial string? Name { get; set; }

    [Operation]
    public Task ResetAsync() => Task.CompletedTask;
}
