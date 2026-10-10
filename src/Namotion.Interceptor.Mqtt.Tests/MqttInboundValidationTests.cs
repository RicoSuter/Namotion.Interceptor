using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Mqtt.Client;
using Namotion.Interceptor.Mqtt.Mapping;
using Namotion.Interceptor.Mqtt.Server;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Validation;
using Xunit;

namespace Namotion.Interceptor.Mqtt.Tests;

/// <summary>
/// An inbound value the context's validation rejects is an expected outcome of untrusted input, not a
/// broken payload, so it is logged as a rejection and must not be reported as a deserialization failure.
/// </summary>
[Trait("Category", "Integration")]
[Collection(MqttNetworkIntegrationCollection.Name)]
public partial class MqttInboundValidationTests
{
    private const string RejectedValueMessage = "Rejected value for topic Temperature";

    [InterceptorSubject]
    public partial class Thermostat
    {
        [Path("mqtt", "Temperature")]
        [Range(85, 96)]
        public partial int Temperature { get; set; }

        public Thermostat()
        {
            Temperature = 90;
        }
    }

    [Fact]
    public async Task WhenClientPublishesValueRejectedByServerValidation_ThenValueIsNotAppliedAndRejectionIsLogged()
    {
        // Arrange
        var brokerPort = GetFreeTcpPort();
        var logger = new RecordingLogger<MqttSubjectServer>();
        var root = new Thermostat(CreateContext(withValidation: true));
        await using var server = CreateServer(root, brokerPort, logger);
        await server.StartAsync(CancellationToken.None);

        using var publisher = new MqttClientFactory().CreateMqttClient();
        try
        {
            await publisher.ConnectAsync(
                new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", brokerPort).Build(),
                CancellationToken.None);

            // Act
            await publisher.PublishStringAsync("Temperature", "120");

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => logger.Warnings.Any(message => message.Contains(RejectedValueMessage)),
                message: "The server should log the validation rejection.");

            Assert.Equal(90, root.Temperature);
            AssertRejectionIsLoggedDistinctly(logger);
        }
        finally
        {
            await publisher.DisconnectAsync();
            await server.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenClientPublishesUndeserializablePayload_ThenDeserializationFailureIsLogged()
    {
        // Arrange
        var brokerPort = GetFreeTcpPort();
        var logger = new RecordingLogger<MqttSubjectServer>();
        var root = new Thermostat(CreateContext(withValidation: true));
        await using var server = CreateServer(root, brokerPort, logger);
        await server.StartAsync(CancellationToken.None);

        using var publisher = new MqttClientFactory().CreateMqttClient();
        try
        {
            await publisher.ConnectAsync(
                new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", brokerPort).Build(),
                CancellationToken.None);

            // Act
            await publisher.PublishStringAsync("Temperature", "not a number");

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => logger.Errors.Any(message => message.Contains("Failed to deserialize MQTT payload for topic Temperature")),
                message: "The server should log the deserialization failure.");

            Assert.Equal(90, root.Temperature);
            Assert.DoesNotContain(logger.Warnings, message => message.Contains(RejectedValueMessage));
        }
        finally
        {
            await publisher.DisconnectAsync();
            await server.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenServerPublishesValueRejectedByClientValidation_ThenValueIsNotAppliedAndRejectionIsLogged()
    {
        // Arrange: only the client validates, so the broker accepts and publishes the out-of-range value.
        var brokerPort = GetFreeTcpPort();
        var serverRoot = new Thermostat(CreateContext(withValidation: false));
        await using var server = CreateServer(serverRoot, brokerPort, NullLogger<MqttSubjectServer>.Instance);

        var logger = new RecordingLogger<MqttSubjectClientSource>();
        var clientRoot = new Thermostat(CreateContext(withValidation: true));
        await using var source = new MqttSubjectClientSource(
            clientRoot,
            new MqttClientConfiguration
            {
                BrokerHost = "127.0.0.1",
                BrokerPort = brokerPort,
                Mapper = CreateMapper()
            },
            logger);

        await server.StartAsync(CancellationToken.None);
        await source.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(
                () => source.Diagnostics.IsOperational == true,
                message: "The client should connect to the broker.");

            // Act: retained, so the value reaches the client even if it subscribes after the publish.
            serverRoot.Temperature = 120;

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => logger.Warnings.Any(message => message.Contains(RejectedValueMessage)),
                message: "The client should log the validation rejection.");

            Assert.Equal(90, clientRoot.Temperature);
            AssertRejectionIsLoggedDistinctly(logger);
        }
        finally
        {
            await source.StopAsync(CancellationToken.None);
            await server.StopAsync(CancellationToken.None);
        }
    }

    private static void AssertRejectionIsLoggedDistinctly(RecordingLogger logger)
    {
        var rejection = Assert.Single(logger.Entries, entry => entry.Message.Contains(RejectedValueMessage));
        Assert.Equal(LogLevel.Warning, rejection.Level);
        Assert.Null(rejection.Exception);
        Assert.Contains("between 85 and 96", rejection.Message);
        Assert.Empty(logger.Errors);
    }

    private static IInterceptorSubjectContext CreateContext(bool withValidation)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        return withValidation ? context.WithDataAnnotationValidation() : context;
    }

    private static MqttSubjectServer CreateServer(Thermostat root, int brokerPort, ILogger<MqttSubjectServer> logger) =>
        new(root,
            new MqttServerConfiguration
            {
                BrokerHost = "127.0.0.1",
                BrokerPort = brokerPort,
                Mapper = CreateMapper(),
                InitialStateDelay = TimeSpan.Zero
            },
            logger);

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
