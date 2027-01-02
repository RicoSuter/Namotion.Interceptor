using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Client;

internal static class DataValueExtensions
{
    /// <summary>
    /// Gets the source timestamp, or the given one if the server sent none.
    /// </summary>
    public static DateTimeOffset GetSourceTimestampOrDefault(this DataValue dataValue, DateTimeOffset defaultTimestamp)
    {
        // Not a plain conversion: it takes the SDK's minimum and maximum, which have no kind, for local time.
        return dataValue.SourceTimestamp == DateTime.MinValue
            ? defaultTimestamp
            : new DateTimeOffset(dataValue.SourceTimestamp.Ticks, TimeSpan.Zero);
    }
}
