using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests;

/// <summary>A configurable subject whose name is null when it is new and cannot be set to null.</summary>
[InterceptorSubject]
public partial class RequiredNameDevice : IConfigurable
{
    [Configuration]
    public partial string? Name { get; set; }

    [Configuration]
    public partial int Channel { get; set; }

    partial void OnNameChanging(ref string? newValue, ref bool cancel) => ArgumentNullException.ThrowIfNull(newValue);

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
