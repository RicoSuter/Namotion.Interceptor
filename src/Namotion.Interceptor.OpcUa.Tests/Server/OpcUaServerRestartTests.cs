using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Tests.Server;

public class OpcUaServerRestartTests
{
    [Fact]
    public async Task WhenTheStartFailsWhileListening_ThenTheListenerIsClosedBeforeTheBackoff()
    {
        // Arrange - the listener is added by hand, so that the test binds no port.
        var directory = Directory.CreateTempSubdirectory().FullName;
        var isClosed = false;
        var listener = new Mock<ITransportListener>();
        listener.Setup(value => value.Close()).Callback(() => Volatile.Write(ref isClosed, true));

        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var configuration = new FailingServerConfiguration
        {
            BaseAddress = "opc.https://localhost:1/", // Nothing listens, because the HTTPS binding is not referenced.
            CertificateStoreBasePath = directory
        };
        using var server = new OpcUaSubjectServer(new DeliveryRuleTestRoot(context), configuration, NullLogger.Instance);
        configuration.OnLoadPredefinedNodes = () =>
        {
            // Raises the backoff to 30 seconds, well past the wait below.
            for (var failure = 0; failure < 5; failure++)
            {
                server.RecordConsecutiveFailure();
            }

            GetTransportListeners(server.CurrentServer!).Add(listener.Object);
            throw new InvalidOperationException("The start fails.");
        };

        try
        {
            // Act
            await server.StartAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => Volatile.Read(ref isClosed),
                timeout: TimeSpan.FromSeconds(15),
                message: "The listener should be closed before the backoff ends.");
        }
        finally
        {
            await server.StopAsync(CancellationToken.None);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static List<ITransportListener> GetTransportListeners(ServerBase server) =>
        (List<ITransportListener>)typeof(ServerBase)
            .GetProperty("TransportListeners", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .GetValue(server)!;

    private sealed class FailingServerConfiguration : OpcUaServerConfiguration
    {
        public Action? OnLoadPredefinedNodes { get; set; }

        public override void LoadPredefinedNodes(NodeStateCollection collection, ISystemContext context) =>
            OnLoadPredefinedNodes!();
    }
}
