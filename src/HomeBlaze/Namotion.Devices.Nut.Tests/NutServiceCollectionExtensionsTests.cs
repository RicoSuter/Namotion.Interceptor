using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Namotion.Devices.Nut.Tests;

public class NutServiceCollectionExtensionsTests
{
    [Fact]
    public void WhenAddingNutServer_ThenItIsRegisteredAsSingletonWithOneActivation()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        // Act
        services.AddNutServer(server => server.HostAddress = "nas.local");
        using var serviceProvider = services.BuildServiceProvider();

        // Assert
        var server = serviceProvider.GetRequiredService<NutServer>();
        Assert.Equal("nas.local", server.HostAddress);
        Assert.Equal(NutServer.DefaultPort, server.Port);
        Assert.Same(server, serviceProvider.GetRequiredService<NutServer>());
        Assert.Single(serviceProvider.GetServices<IHostedService>());
    }
}
