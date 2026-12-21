using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Connectors.Diagnostics;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>A connector without a transport, whose diagnostics a test drives through <see cref="Metrics"/>.</summary>
internal sealed class FakeConnector : IHostedService
{
    public FakeConnector()
    {
        Diagnostics = new ConnectorDiagnostics(Metrics);
    }

    public ConnectorMetrics Metrics { get; } = new();

    public ConnectorDiagnostics Diagnostics { get; }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
