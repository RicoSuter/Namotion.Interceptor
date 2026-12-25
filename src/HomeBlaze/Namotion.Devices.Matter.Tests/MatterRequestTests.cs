using System.Net.WebSockets;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests;

public class MatterRequestTests
{
    [Theory]
    [InlineData("commission_with_code", " The device can still appear in the list.")]
    [InlineData("parse_onboarding_payload", "")]
    [InlineData("set_wifi_credentials", "")]
    [InlineData("remove_node", "")]
    [InlineData("device_command", "")]
    public async Task WhenConnectionClosesWhileARequestWaits_ThenOperationSaysSoInPlainWords(string command, string consequence)
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        session.Server.LeaveUnansweredRequestsOpen = true;
        var node = session.Controller.Nodes[7];
        Task request = command switch
        {
            "commission_with_code" => session.Controller.CommissionAsync("MT:Y.K90AFN00A90648G00", networkOnly: true, CancellationToken.None),
            "parse_onboarding_payload" => session.Controller.PlanCommissioningAsync("34970112332", CancellationToken.None),
            "set_wifi_credentials" => session.Controller.SetWifiCredentialsAsync("network", "password", CancellationToken.None),
            "remove_node" => node.RemoveAsync(CancellationToken.None),
            _ => ((OnOffCluster)node.Devices[1].Clusters[OnOff.Id]).OffAsync()
        };
        await session.Server.ReadRequestAsync(command);

        // Act
        await session.Controller.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => request);
        Assert.Equal("The connection to the Matter server was closed." + consequence, exception.Message);
        Assert.IsType<ObjectDisposedException>(exception.InnerException);
    }

    [Fact]
    public async Task WhenConnectionIsLostWhileAnAttributeWriteWaits_ThenTheWriteSaysSoInPlainWords()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(MatterNodeBuilder.CreateLight().Build());
        session.Server.LeaveUnansweredRequestsOpen = true;
        var onOff = (OnOffCluster)session.Controller.Nodes[7].Devices[1].Clusters[OnOff.Id];
        var write = onOff.SetOnTimeAsync(10);
        await session.Server.ReadRequestAsync("write_attribute");

        // Act
        session.Server.CloseClient();

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => write);
        Assert.Equal("The connection to the Matter server was lost.", exception.Message);
        Assert.IsType<WebSocketException>(exception.InnerException);
    }
}
