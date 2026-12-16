using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Abstractions.Tests;

public class HistoryColumnsTests
{
    private enum SampleEnum
    {
        A,
        B
    }

    [Theory]
    [InlineData(typeof(double))]
    [InlineData(typeof(float))]
    [InlineData(typeof(double?))]
    [InlineData(typeof(float?))]
    [InlineData(typeof(decimal))]
    [InlineData(typeof(decimal?))]
    public void WhenTypeIsDoubleFloatOrDecimal_ThenColumnIsDouble(Type type)
    {
        // Arrange & Act
        var column = HistoryColumns.GetValueColumnFor(type);

        // Assert
        Assert.Equal(ValueColumn.Double, column);
    }

    [Theory]
    [InlineData(typeof(long))]
    [InlineData(typeof(int))]
    [InlineData(typeof(short))]
    [InlineData(typeof(sbyte))]
    [InlineData(typeof(byte))]
    [InlineData(typeof(ushort))]
    [InlineData(typeof(uint))]
    [InlineData(typeof(ulong))]
    [InlineData(typeof(bool))]
    [InlineData(typeof(long?))]
    [InlineData(typeof(int?))]
    [InlineData(typeof(ulong?))]
    [InlineData(typeof(bool?))]
    public void WhenTypeIsIntegerOrBool_ThenColumnIsLong(Type type)
    {
        // Arrange & Act
        var column = HistoryColumns.GetValueColumnFor(type);

        // Assert
        Assert.Equal(ValueColumn.Long, column);
    }

    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(SampleEnum))]
    [InlineData(typeof(SampleEnum?))]
    public void WhenTypeIsStringOrEnum_ThenColumnIsJson(Type type)
    {
        // Arrange & Act
        var column = HistoryColumns.GetValueColumnFor(type);

        // Assert
        Assert.Equal(ValueColumn.Json, column);
    }

    [Theory]
    [InlineData(typeof(ulong))]
    [InlineData(typeof(ulong?))]
    public void WhenTypeIsUlong_ThenIsUlongPropertyIsTrue(Type type)
    {
        // Arrange & Act
        var result = HistoryColumns.IsUlongProperty(type);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(typeof(long))]
    [InlineData(typeof(uint))]
    [InlineData(typeof(double))]
    [InlineData(typeof(int))]
    [InlineData(typeof(string))]
    public void WhenTypeIsNotUlong_ThenIsUlongPropertyIsFalse(Type type)
    {
        // Arrange & Act
        var result = HistoryColumns.IsUlongProperty(type);

        // Assert
        Assert.False(result);
    }

    [Theory]
    [InlineData(typeof(double))]
    [InlineData(typeof(float))]
    [InlineData(typeof(long))]
    [InlineData(typeof(int))]
    [InlineData(typeof(short))]
    [InlineData(typeof(sbyte))]
    [InlineData(typeof(byte))]
    [InlineData(typeof(ushort))]
    [InlineData(typeof(uint))]
    [InlineData(typeof(ulong))]
    [InlineData(typeof(bool))]
    [InlineData(typeof(decimal))]
    [InlineData(typeof(string))]
    [InlineData(typeof(SampleEnum))]
    [InlineData(typeof(double?))]
    [InlineData(typeof(int?))]
    [InlineData(typeof(decimal?))]
    [InlineData(typeof(SampleEnum?))]
    public void WhenTypeMapsToAValueColumn_ThenItIsRecordable(Type type)
    {
        // Arrange & Act
        var result = HistoryColumns.IsRecordable(type);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(typeof(object))]
    [InlineData(typeof(Guid))]
    [InlineData(typeof(List<int>))]
    [InlineData(typeof(HistoryColumnsTests))]
    public void WhenTypeMapsToNoValueColumn_ThenItIsNotRecordable(Type type)
    {
        // Arrange & Act
        var result = HistoryColumns.IsRecordable(type);

        // Assert
        Assert.False(result);
    }

    [Theory]
    [InlineData(typeof(double?), typeof(double))]
    [InlineData(typeof(ulong?), typeof(ulong))]
    [InlineData(typeof(SampleEnum?), typeof(SampleEnum))]
    [InlineData(typeof(double), typeof(double))]
    [InlineData(typeof(SampleEnum), typeof(SampleEnum))]
    [InlineData(typeof(string), typeof(string))]
    [InlineData(typeof(List<int>), typeof(List<int>))]
    [InlineData(typeof(KeyValuePair<int, int>), typeof(KeyValuePair<int, int>))]
    [InlineData(typeof(Nullable<>), typeof(Nullable<>))]
    public void WhenTypeIsUnwrapped_ThenResultMatchesNullableGetUnderlyingType(Type type, Type expected)
    {
        // Act
        var first = HistoryColumns.UnwrapNullable(type);
        var cached = HistoryColumns.UnwrapNullable(type);

        // Assert
        Assert.Equal(expected, first);
        Assert.Equal(expected, cached);
        Assert.Equal(Nullable.GetUnderlyingType(type) ?? type, first);
    }

    [Theory]
    [InlineData(typeof(double?))]
    [InlineData(typeof(ulong?))]
    [InlineData(typeof(SampleEnum?))]
    [InlineData(typeof(double))]
    [InlineData(typeof(string))]
    [InlineData(typeof(List<int>))]
    public void WhenTypeIsClassifiedRepeatedly_ThenNothingIsAllocated(Type type)
    {
        // Arrange
        Classify(type);

        // Act
        var allocated = MeasureClassifyAllocations(type);

        // Assert
        Assert.Equal(0, allocated);
    }

    private static void Classify(Type type)
    {
        HistoryColumns.GetValueColumnFor(type);
        HistoryColumns.IsRecordable(type);
        HistoryColumns.IsUlongProperty(type);
    }

    // A GC from a parallel test can make the runtime rebuild a cache it trims or holds weakly, which allocates once in
    // whichever measurement it falls into; only an allocation in every round comes from the classification.
    private static long MeasureClassifyAllocations(Type type)
    {
        var allocated = long.MaxValue;
        for (var round = 0; round < 3 && allocated > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var iteration = 0; iteration < 100; iteration++)
            {
                Classify(type);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        return allocated;
    }
}
