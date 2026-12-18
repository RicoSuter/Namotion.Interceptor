using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// The root subject of the tests, which holds the OPC UA subjects and a value the server exposes.
/// </summary>
[InterceptorSubject]
public partial class OpcUaTestRoot : IConfigurable
{
    public OpcUaTestRoot()
    {
        Temperature = 21.5m;
        Server = null;
        Client = null;
    }

    [State]
    public partial decimal Temperature { get; set; }

    public partial OpcUaServer? Server { get; set; }

    public partial OpcUaClient? Client { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
