using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Mqtt.Client;
using Namotion.Interceptor.Mqtt.Mapping;
using Namotion.Interceptor.Mqtt.Server;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace Namotion.Interceptor.Mqtt.Tests;

/// <summary>
/// Without a registry the connectors cannot resolve a single topic, so they would run but publish and
/// subscribe to nothing. Starting must fail instead, naming the missing configuration.
/// </summary>
public partial class MqttRegistryRequirementTests
{
    [InterceptorSubject]
    public partial class RegistryTestRoot
    {
        [Path("mqtt", "Name")]
        public partial string Name { get; set; }

        public RegistryTestRoot()
        {
            Name = string.Empty;
        }
    }

    [Fact]
    public async Task WhenServerContextHasNoRegistry_ThenStartThrowsInvalidOperationException()
    {
        // Arrange
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking();

        await using var server = new MqttSubjectServer(
            new RegistryTestRoot(context),
            new MqttServerConfiguration
            {
                BrokerHost = "127.0.0.1",
                BrokerPort = GetFreeTcpPort(),
                Mapper = CreateMapper()
            },
            NullLogger<MqttSubjectServer>.Instance);

        try
        {
            // Act & Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => server.StartAsync(CancellationToken.None));
            Assert.Contains("WithRegistry()", exception.Message);
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenClientContextHasNoRegistry_ThenStartThrowsInvalidOperationException()
    {
        // Arrange
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking();

        await using var source = new MqttSubjectClientSource(
            new RegistryTestRoot(context),
            new MqttClientConfiguration
            {
                BrokerHost = "127.0.0.1",
                BrokerPort = GetFreeTcpPort(),
                Mapper = CreateMapper()
            },
            NullLogger<MqttSubjectClientSource>.Instance);

        try
        {
            // Act & Assert
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => source.StartAsync(CancellationToken.None));
            Assert.Contains("WithRegistry()", exception.Message);
        }
        finally
        {
            await source.StopAsync(CancellationToken.None);
        }
    }

    private static MqttCompositeMapper CreateMapper() => new(
        new MqttPathProviderMapper(new AttributeBasedPathProvider("mqtt", '/')),
        new MqttAttributeMapper("mqtt"));

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
