using Namotion.Interceptor.OpcUa.Client;
using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class DataValueExtensionsTests
{
    [Fact]
    public void WhenTheServerSentNoSourceTimestamp_ThenTheDefaultIsUsed()
    {
        // Arrange
        var defaultTimestamp = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        // Act
        var timestamp = new DataValue().GetSourceTimestampOrDefault(defaultTimestamp);

        // Assert
        Assert.Equal(defaultTimestamp, timestamp);
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)] // The SDK decodes the maximum without a kind.
    public void WhenTheServerSentASourceTimestamp_ThenItIsTakenAsUtc(DateTimeKind kind)
    {
        // Arrange
        var maximum = DateTime.SpecifyKind(DateTime.MaxValue, kind);

        // Act
        var timestamp = new DataValue { SourceTimestamp = maximum }.GetSourceTimestampOrDefault(DateTimeOffset.UnixEpoch);

        // Assert
        Assert.Equal(DateTimeOffset.MaxValue, timestamp);
    }
}
