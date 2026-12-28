using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Client;

internal static class DataValueExtensions
{
    /// <summary>
    /// Gets the source timestamp, or the given one if the server sent none.
    /// </summary>
    public static DateTimeOffset GetSourceTimestampOrDefault(this DataValue dataValue, DateTimeOffset defaultTimestamp)
    {
        // The SDK leaves the kind of its minimum and maximum unspecified, which a plain conversion takes for local
        // time and, depending on the time zone, throws.
        return dataValue.SourceTimestamp == DateTime.MinValue
            ? defaultTimestamp
            : new DateTimeOffset(DateTime.SpecifyKind(dataValue.SourceTimestamp, DateTimeKind.Utc));
    }
}
