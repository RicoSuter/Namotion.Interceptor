using System.Text.Json;
using HomeBlaze.History.Abstractions;
using Xunit;

namespace HomeBlaze.History.Parity.Tests;

public class JsonValueParityTests
{
    private static readonly DateTimeOffset Base = ParityClock.Base;

    private static JsonElement Coordinate(double latitude, double longitude) =>
        JsonSerializer.SerializeToElement(new { latitude, longitude });

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenJsonObjectIsRecorded_ThenRawQueryReturnsItAcrossStores(ParityStoreFactory factory)
    {
        // Arrange
        using var store = factory.Create();
        store.Record("/a/Location", Base.AddSeconds(1), Coordinate(47.5, 8.25), typeof(JsonElement));
        store.Record("/a/Location", Base.AddSeconds(2), null, typeof(JsonElement));
        await store.FlushAsync();

        // Act
        var series = store.Query(new HistoryQuery("/a/Location", Base, Base.AddSeconds(10))
        {
            Aggregation = HistoryAggregations.Last,
            MaxPoints = 1000
        });

        // Assert
        Assert.Equal(2, series.Points.Length);
        Assert.Equal("""{"latitude":47.5,"longitude":8.25}""", series.Points[0].Json!.Value.GetRawText());
        Assert.Null(series.Points[0].Number);
        Assert.Null(series.Points[1].Json);
        Assert.Null(series.Points[1].Number);
    }

    [Theory]
    [MemberData(nameof(FirstOrLastCases))]
    public async Task WhenJsonObjectIsBucketedWithFirstOrLast_ThenBucketHoldsThatObjectAcrossStores(
        ParityStoreFactory factory, string aggregation, string expectedJson)
    {
        // Arrange
        using var store = factory.Create();
        store.Record("/a/Location", Base.AddSeconds(1), Coordinate(47.5, 8.25), typeof(JsonElement));
        store.Record("/a/Location", Base.AddSeconds(3), Coordinate(47.75, 8.5), typeof(JsonElement));
        await store.FlushAsync();

        // Act
        var series = store.Query(new HistoryQuery("/a/Location", Base, Base.AddSeconds(10))
        {
            Bucket = TimeSpan.FromSeconds(10),
            Aggregation = aggregation,
            MaxPoints = 1000
        });

        // Assert
        var point = Assert.Single(series.Points);
        Assert.Equal(expectedJson, point.Json!.Value.GetRawText());
    }

    public static TheoryData<ParityStoreFactory, string, string> FirstOrLastCases()
    {
        var cases = new TheoryData<ParityStoreFactory, string, string>();
        foreach (var factory in ParityStores.Factories)
        {
            cases.Add(factory, HistoryAggregations.First, """{"latitude":47.5,"longitude":8.25}""");
            cases.Add(factory, HistoryAggregations.Last, """{"latitude":47.75,"longitude":8.5}""");
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenJsonObjectIsBucketedWithCount_ThenBucketHoldsCountAcrossStores(ParityStoreFactory factory)
    {
        // Arrange
        using var store = factory.Create();
        store.Record("/a/Location", Base.AddSeconds(1), Coordinate(47.5, 8.25), typeof(JsonElement));
        store.Record("/a/Location", Base.AddSeconds(3), Coordinate(47.75, 8.5), typeof(JsonElement));
        await store.FlushAsync();

        // Act
        var series = store.Query(new HistoryQuery("/a/Location", Base, Base.AddSeconds(10))
        {
            Bucket = TimeSpan.FromSeconds(10),
            Aggregation = HistoryAggregations.Count,
            MaxPoints = 1000
        });

        // Assert
        var point = Assert.Single(series.Points);
        Assert.Equal(2d, point.Number);
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenNumericAggregationOnJsonObject_ThenThrowsAcrossStores(ParityStoreFactory factory)
    {
        // Arrange
        using var store = factory.Create();
        store.Record("/a/Location", Base.AddSeconds(1), Coordinate(47.5, 8.25), typeof(JsonElement));
        await store.FlushAsync();

        // Act & Assert
        Assert.Throws<HistoryAggregationNotSupportedException>(() =>
            store.Query(new HistoryQuery("/a/Location", Base, Base.AddSeconds(10))
            {
                Bucket = TimeSpan.FromSeconds(10),
                Aggregation = HistoryAggregations.SampleAverage,
                MaxPoints = 1000
            }));
    }

    [Theory]
    [MemberData(nameof(ParityStores.Stores), MemberType = typeof(ParityStores))]
    public async Task WhenJsonObjectExceedsMaxJsonSize_ThenOversizePlaceholderAcrossStores(ParityStoreFactory factory)
    {
        // Arrange - the parity stores cap JSON at 8192 characters of raw text.
        using var store = factory.Create();
        var big = JsonSerializer.SerializeToElement(new { note = new string('x', 20_000) });
        store.Record("/a/Location", Base.AddSeconds(1), big, typeof(JsonElement));
        await store.FlushAsync();

        // Act
        var series = store.Query(new HistoryQuery("/a/Location", Base, Base.AddSeconds(10))
        {
            Aggregation = HistoryAggregations.Last,
            MaxPoints = 1000
        });

        // Assert
        var point = Assert.Single(series.Points);
        Assert.True(point.Json!.Value.TryGetProperty("$oversize", out var flag) && flag.GetBoolean());
        Assert.Equal(big.GetRawText().Length, point.Json!.Value.GetProperty("size").GetInt32());
    }
}
