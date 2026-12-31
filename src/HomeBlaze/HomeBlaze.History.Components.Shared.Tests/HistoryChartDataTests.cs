using System.Globalization;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Components.Shared.Tests;

public class HistoryChartDataTests
{
    private static readonly DateTimeOffset From = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = From.AddHours(2);

    [Fact]
    public void WhenBarsHaveNoBucket_ThenItIsAnArgumentError()
    {
        // Arrange
        var data = new HistoryChartData(From, To) { Lines = [Line("Import", StateUnit.KilowattHour)], IsBars = true };

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("Bucket", exception.Message);
    }

    [Fact]
    public void WhenBarsHaveSeveralUnits_ThenTheErrorNamesTheLines()
    {
        // Arrange
        var data = new HistoryChartData(From, To)
        {
            Bucket = TimeSpan.FromHours(1),
            Lines = [Line("Import", StateUnit.KilowattHour), Line("Outside", StateUnit.DegreeCelsius)],
            IsBars = true
        };

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("'Outside'", exception.Message);
        Assert.Contains("'Import'", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenPointsAreNotInTimeOrder_ThenTheErrorNamesTheLine(bool isBars)
    {
        // Arrange
        var data = CreateData(isBars, 60, 0);

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("'Import'", exception.Message);
        Assert.Contains("time order", exception.Message);
    }

    [Fact]
    public void WhenTwoBarsAreInTheSameBucket_ThenTheErrorNamesTheLine()
    {
        // Arrange
        var data = CreateData(isBars: true, 60, 60);

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("'Import' has two bars", exception.Message);
    }

    [Fact]
    public void WhenALineHasTwoPointsAtTheSameTime_ThenTheDataIsValid()
    {
        // Arrange
        var data = CreateData(isBars: false, 60, 60);

        // Act
        var exception = Record.Exception(data.Validate);

        // Assert
        Assert.Null(exception);
    }

    [Theory]
    [InlineData(false, -1, "2026-06-01T00:30:00Z")]
    [InlineData(false, 121, "2026-06-01T00:00:00Z")]
    [InlineData(true, -60, "2026-06-01T00:30:00Z")]
    [InlineData(true, 180, "2026-06-01T00:00:00Z")]
    public void WhenAPointIsOutsideTheWindow_ThenTheErrorNamesTheLine(bool isBars, int minute, string from)
    {
        // Arrange
        var data = CreateData(isBars, minute) with { From = DateTimeOffset.Parse(from, CultureInfo.InvariantCulture) };

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("'Import' must be in the window", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheFirstBucketStartsBeforeTheWindow_ThenItsPointIsValid(bool isBars)
    {
        // Arrange
        var data = CreateData(isBars, 0, 60) with { From = From.AddMinutes(30) };

        // Act
        var exception = Record.Exception(data.Validate);

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public void WhenTheWindowEndsBeforeItStarts_ThenItIsAnArgumentError()
    {
        // Arrange
        var data = new HistoryChartData(From, From.AddHours(-1));

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("window", exception.Message);
    }

    [Fact]
    public void WhenLinesHaveSeveralUnits_ThenTheDataIsValid()
    {
        // Arrange
        var data = new HistoryChartData(From, To)
        {
            Lines = [Line("Import", StateUnit.KilowattHour), Line("Outside", StateUnit.DegreeCelsius)]
        };

        // Act
        var exception = Record.Exception(data.Validate);

        // Assert
        Assert.Null(exception);
    }

    [Theory]
    [InlineData(10, 60, 60, 120)]
    [InlineData(0, 50, 60, 120)]
    [InlineData(0, 70, 60, 120)]
    [InlineData(0, 60, 60, 110)]
    [InlineData(0, -10, -10, 120)]
    public void WhenTheSegmentsOfABandDoNotFillTheWindow_ThenTheErrorNamesTheBand(
        int firstStart, int firstEnd, int secondStart, int secondEnd)
    {
        // Arrange
        var data = new HistoryChartData(From, To)
        {
            Bands = [new HistoryChartBand("Pump", [Segment(firstStart, firstEnd, "On"), Segment(secondStart, secondEnd, "Off")])]
        };

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(data.Validate);
        Assert.Contains("'Pump'", exception.Message);
    }

    [Fact]
    public void WhenTheSegmentsOfABandFillTheWindow_ThenTheDataIsValid()
    {
        // Arrange
        var data = new HistoryChartData(From, To)
        {
            Bands = [new HistoryChartBand("Pump", [Segment(0, 60, "On"), Segment(60, 120, null, isUnknown: true)])]
        };

        // Act
        var exception = Record.Exception(data.Validate);

        // Assert
        Assert.Null(exception);
    }

    private static HistoryChartData CreateData(bool isBars, params int[] minutes) => new(From, To)
    {
        Bucket = TimeSpan.FromHours(1),
        Lines = [new HistoryChartLine("Import", "#2979FF", [.. minutes.Select(minute => new HistoryPoint(From.AddMinutes(minute), 1, null))])],
        IsBars = isBars
    };

    private static HistoryChartLine Line(string label, StateUnit unit) => new(label, "#2979FF", []) { Unit = unit };

    private static HistoryStateSegment Segment(int startMinutes, int endMinutes, string? label, bool isUnknown = false) =>
        new(From.AddMinutes(startMinutes), From.AddMinutes(endMinutes), label) { IsUnknown = isUnknown };
}
