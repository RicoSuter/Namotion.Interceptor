using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.SerialApi;

public class NetworkManagementFramesTests
{
    [Fact]
    public void WhenRequestsAreCreated_ThenTheyUseAnyNodeOrStopWithHighPowerAndNetworkWide()
    {
        // Act & Assert
        Assert.Equal(new byte[] { 0xC1, 0x42 }, NetworkManagementFrames.Start(0x42));
        Assert.Equal(new byte[] { 0xC5, 0x00 }, NetworkManagementFrames.Stop(0x00));
    }

    [Theory]
    [InlineData("42 03 18 04 04 10 01 25", 24)]
    [InlineData("42 03 E8 04 04 10 01 25", 232)]
    [InlineData("42 04 01 05 02 02 01 20 25 99", 1)]
    [InlineData("42 03 00 04 04 10 01 25", null)]
    [InlineData("42 03 E9 04 04 10 01 25", null)]
    [InlineData("42 03 18 03 04 10 01", null)]
    [InlineData("42 03 18 05 04 10 01 25", null)]
    [InlineData("42 03 18", null)]
    [InlineData("42 03", null)]
    public void WhenAnAssignedNodeIdIsParsed_ThenOnlyAValidIdWithCompleteNodeInformationIsAccepted(string payload, int? expectedNodeId)
    {
        // Act
        var isParsed = NetworkManagementFrames.TryParseAssignedNodeId(Convert.FromHexString(payload.Replace(" ", "", StringComparison.Ordinal)), out var nodeId);

        // Assert
        Assert.Equal(expectedNodeId is not null, isParsed);
        Assert.Equal(expectedNodeId ?? nodeId, nodeId);
    }
}
