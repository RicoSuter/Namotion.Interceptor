using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Devices.Matter.ThreadNetwork;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Matter;
using Namotion.Matter.Server;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Integration;

[Collection(MatterServerCollection.Name)]
[Trait("Category", "Integration")]
public class MatterControllerIntegrationTests(MatterServerFixture fixture)
{
    [Fact]
    public async Task WhenTheBorderRouterHasNoNetwork_ThenTheServerGetsTheCreatedOneInHomeBlazesEntryAndTheDefaultStaysUnset()
    {
        // Arrange
        await using var router = await FakeThreadBorderRouter.StartAsync(useUnixSocket: true);
        await using var connection = await MatterServerController.ConnectAsync(fixture.UnixUrl);
        var controller = new MatterController(NullLogger<MatterController>.Instance)
        {
            ServerUrl = fixture.UnixUrl.ToString(),
            ThreadBorderRouterUrl = router.Url
        };
        ((IInterceptorSubject)controller).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());

        // Act
        await controller.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(
                () => controller is { IsThreadDatasetSet: true, ThreadState: ThreadBorderRouterState.Leader } && controller.GetThreadEntryId() is not null,
                () => controller.ThreadProblem ?? controller.StatusMessage);

            // Assert
            var dataset = ThreadDataset.TryParse(router.Dataset!)!;
            Assert.Equal(dataset.EntryId, controller.GetThreadEntryId());
            var credentials = await connection.GetThreadCredentialsAsync();
            var network = Assert.Single(credentials, entry => entry.Id == dataset.EntryId);
            Assert.Equal(controller.ThreadNetworkName, network.NetworkName);
            Assert.Equal(dataset.ExtendedPanId, network.ExtendedPanId);
            var defaultEntry = Assert.Single(credentials, entry => entry.Id == MatterThreadCredentialSummary.DefaultId);
            Assert.Null(defaultEntry.NetworkName);
            Assert.False(connection.ServerInfo.ThreadCredentialsSet);
            Assert.Null(controller.ThreadProblem);
        }
        finally
        {
            await controller.StopAsync(CancellationToken.None);
            controller.Dispose();
        }
    }

    [Fact]
    public async Task WhenVirtualLightIsCommissioned_ThenItAppearsAsLightAndFollowsCommands()
    {
        // Arrange
        var controller = new MatterController(NullLogger<MatterController>.Instance) { ServerUrl = fixture.UnixUrl.ToString() };
        ((IInterceptorSubject)controller).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry());
        await controller.StartAsync(CancellationToken.None);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => controller.IsConnected, () => controller.StatusMessage);

            // Act: commission with the QR code, whose full discriminator finds only this run's light
            using var commissioningTimeout = new CancellationTokenSource(TestTimeouts.Default);
            var nodeId = await controller.CommissionAsync(fixture.LightQrCode, networkOnly: true, commissioningTimeout.Token);
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes.ContainsKey(nodeId));
            var node = controller.Nodes[nodeId];
            await AsyncTestHelpers.WaitUntilAsync(() => node.Devices.Values.OfType<MatterOnOffLight>().Any(light => light.IsOn is not null));
            var light = node.Devices.Values.OfType<MatterOnOffLight>().Single();
            var wasOn = light.IsOn!.Value;

            // Act: switch through the HomeBlaze interface, which the light confirms with an attribute report
            if (wasOn)
            {
                await light.TurnOffAsync(CancellationToken.None);
            }
            else
            {
                await light.TurnOnAsync(CancellationToken.None);
            }

            await AsyncTestHelpers.WaitUntilAsync(() => light.IsOn == !wasOn);

            // Assert
            Assert.True(node.IsConnected);
            Assert.Equal("Namotion", node.Manufacturer);

            // Act: remove
            await node.RemoveAsync(CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(() => !controller.Nodes.ContainsKey(node.NodeId));
        }
        finally
        {
            await controller.StopAsync(CancellationToken.None);
            controller.Dispose();
        }
    }
}
