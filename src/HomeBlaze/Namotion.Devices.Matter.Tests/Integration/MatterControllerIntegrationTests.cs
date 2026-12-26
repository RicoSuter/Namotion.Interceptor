using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Matter.Devices.Lights;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Integration;

[Collection(MatterServerCollection.Name)]
[Trait("Category", "Integration")]
public class MatterControllerIntegrationTests(MatterServerFixture fixture)
{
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
            var knownNodes = controller.Nodes.Keys.ToHashSet();

            // Act: commission with the QR code, whose full discriminator finds only this run's light
            using var commissioningTimeout = new CancellationTokenSource(TestTimeouts.Default);
            await controller.CommissionAsync(fixture.LightQrCode, networkOnly: true, commissioningTimeout.Token);
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes.Keys.Any(nodeId => !knownNodes.Contains(nodeId)));
            var node = controller.Nodes.Values.Single(candidate => !knownNodes.Contains(candidate.NodeId));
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
