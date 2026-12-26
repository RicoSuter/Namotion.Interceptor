using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>
/// What the root configuration file deserializes into, so the real <see cref="HomeBlaze.Services.RootManager"/>
/// can reach its loaded state. A server exposing it gives a client <see cref="Temperature"/> to monitor.
/// </summary>
[InterceptorSubject]
public partial class TestRoot : IConfigurable
{
    [Configuration]
    public partial string Name { get; set; }

    [State]
    public partial decimal Temperature { get; set; }

    public TestRoot()
    {
        Name = string.Empty;
        Temperature = 21.5m;
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
