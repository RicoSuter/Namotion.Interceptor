using Namotion.Interceptor.OpcUa.Client;
using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

public class DataValueExtensionsTests
{
    [Fact]
    public void WhenTheSourceTimestampHasNoKind_ThenItIsTakenAsUtc()
    {
        // Arrange
        var dataValue = new DataValue { SourceTimestamp = DateTime.MaxValue }; // As the SDK decodes the maximum.

        // Act
        var timestamp = dataValue.GetSourceTimestampOrDefault(DateTimeOffset.UnixEpoch);

        // Assert
        Assert.Equal(DateTimeOffset.MaxValue, timestamp);
    }
}
