using Namotion.ZWave.Network;

namespace Namotion.ZWave.Tests.Network;

public class NetworkOperationLimitsTests
{
    private static readonly ZWaveProtocolInfo Listening = new(true, false, true, 4, false, false, false, 0x04, 0x10, 0x01);
    private static readonly ZWaveProtocolInfo FrequentListening = Listening with { IsListening = false, IsFrequentListening = true };
    private static readonly ZWaveProtocolInfo Sleeping = Listening with { IsListening = false };

    [Theory]
    [InlineData(false, 76_000 + 2 * 217 + 3_517)]
    [InlineData(true, 76_000 + 2 * 217 + 3_517 + 6 * 732)]
    public void WhenTheNetworkHasNodes_ThenTheProtocolDoneLimitGrowsWithThem(bool isController, int expectedMilliseconds)
    {
        // Act
        var limit = NetworkOperationLimits.GetProtocolDone([Listening, Listening, FrequentListening, Sleeping], nodeCount: 6, isController);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), limit);
    }

    [Fact]
    public void WhenTheLimitsAreRead_ThenTheyAreTheOnesOfTheDesign()
    {
        // Act & Assert
        Assert.Equal(TimeSpan.FromSeconds(30), NetworkOperationLimits.Ready);
        Assert.Equal(TimeSpan.FromMinutes(2), NetworkOperationLimits.DefaultWindow);
        Assert.Equal(TimeSpan.FromMinutes(5), NetworkOperationLimits.MaximumWindow);
        Assert.Equal(TimeSpan.FromSeconds(60), NetworkOperationLimits.AssignedId);
        Assert.Equal(TimeSpan.FromSeconds(14), NetworkOperationLimits.ReportedId);
        Assert.Equal(TimeSpan.FromSeconds(30), NetworkOperationLimits.RemovalDone);
        Assert.Equal(TimeSpan.FromSeconds(30), NetworkOperationLimits.StopAnswer);
        Assert.Equal(TimeSpan.FromSeconds(60), NetworkOperationLimits.Cleanup);
        Assert.Equal(TimeSpan.FromSeconds(5), NetworkOperationLimits.StopOnConnect);
        Assert.Equal(TimeSpan.FromSeconds(5), NetworkOperationLimits.StopOnDisposal);
        Assert.Equal(TimeSpan.FromSeconds(125), NetworkOperationLimits.FailedNodeRemoval);
        Assert.Equal(TimeSpan.FromSeconds(10), NetworkOperationLimits.NodeIdAssignedCallback);
        Assert.Equal(TimeSpan.FromMinutes(2), NetworkOperationLimits.InterviewPriority);
    }
}
