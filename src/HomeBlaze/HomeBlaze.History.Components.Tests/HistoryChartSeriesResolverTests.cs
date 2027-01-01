using System.Numerics;
using System.Reflection;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.History;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Components;
using HomeBlaze.History.Components.Shared;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.History.Components.Tests;

public class HistoryChartSeriesResolverTests
{
    private static readonly IReadOnlySet<string> AllAggregations =
        new HashSet<string>(HistoryAggregations.All, StringComparer.Ordinal);

    private static HistoryChartSeriesInfo Line(
        string label, StateUnit unit = StateUnit.Default, bool hasHistory = true, string? color = null, string? aggregation = null) =>
        new(label, color, null, HistoryChartSeriesKind.Line, unit, hasHistory, IsCumulative: false, aggregation);

    private static HistoryChartSeriesInfo Band(string label, StateUnit unit = StateUnit.Default) =>
        new(label, null, null, HistoryChartSeriesKind.Band, unit, HasHistory: true, IsCumulative: false);

    // The default height and refresh interval of a chart, which are no error.
    private static string? FindArgumentError(
        string? range, string? bucket, string? aggregation, IReadOnlyList<HistoryChartSeriesInfo> series,
        HistoryChartKind kind = HistoryChartKind.Auto, bool showValues = false, bool isCompact = false,
        double? axisMinimum = null, double? axisMaximum = null) =>
        HistoryChartSeriesResolver.FindArgumentError(
            range, bucket, aggregation, 300, TimeSpan.FromMinutes(1), kind, showValues, isCompact, axisMinimum, axisMaximum, series);

    private static HistoryChartSeriesInfo Counter(string label, string? aggregation = null) =>
        new(label, null, null, HistoryChartSeriesKind.Line, StateUnit.WattHour, HasHistory: true, IsCumulative: true, aggregation);

    private static IReadOnlyList<HistoryChartSeriesInfo> Resolve(SubjectPathResolver resolver, HistoryChart chart) =>
        HistoryChartSeriesResolver.Resolve(
            resolver, chart.Series, chart.Series.Select(HistoryChartSeriesConfiguration.Read).ToArray(), chart.Aggregation, FixedPermissions.Unrestricted);

    [Fact]
    public void WhenAChartIsCreated_ThenItHasTheDocumentedDefaults()
    {
        // Act
        var chart = new HistoryChart();

        // Assert
        Assert.Equal("24h", chart.Range);
        Assert.Equal("Auto", chart.Bucket);
        Assert.Equal(300, chart.Height);
        Assert.Equal(TimeSpan.FromSeconds(60), chart.RefreshInterval);
        Assert.False(chart.Compact);
        Assert.Equal(HistoryChartKind.Auto, chart.Kind);
        Assert.False(chart.ShowValues);
        Assert.False(chart.ShowLegendValues);
        Assert.Null(chart.AxisMinimum);
        Assert.Null(chart.AxisMaximum);
        Assert.Null(chart.Aggregation);
        Assert.Empty(chart.Series);
    }

    [Fact]
    public void WhenTheSeriesPathIsPicked_ThenNumbersBooleansAndEnumsAreOffered()
    {
        // Act
        var attribute = typeof(HistoryChartSeries).GetProperty(nameof(HistoryChartSeries.Path))!
            .GetCustomAttribute<SubjectPathAttribute>()!;

        // Assert
        Assert.Equal(SubjectPathKind.Property, attribute.Kind);
        Assert.Equal([typeof(INumber<>), typeof(bool), typeof(Enum)], attribute.ValueTypes);
        Assert.False(attribute.IsWritable);
        Assert.Null(attribute.SubjectType);
    }

    [Fact]
    public void WhenTypesAreOfferedForCreation_ThenTheChartIsOfferedAndASeriesIsNot()
    {
        // Arrange
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(HistoryChart), typeof(HistoryChartSeries)]);
        var catalog = new SubjectTypeCatalog(new SubjectTypeRegistry(typeProvider));

        // Act
        var descriptors = catalog.GetCreatableTypes([]);

        // Assert
        Assert.Equal([typeof(HistoryChart)], descriptors.Select(descriptor => descriptor.Type));
    }

    [Fact]
    public void WhenLinesShareAUnit_ThenThereIsNoError()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Line("Pump"), Band("Status", StateUnit.DegreeCelsius), Line("Fan")];

        // Act
        var error = FindArgumentError("24h", "Auto", null, series);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenALineHasAnotherUnitThanTheFirstLine_ThenTheErrorNamesBoth()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Band("Status"), Line("Pump"), Line("Temperature", StateUnit.DegreeCelsius)];

        // Act
        var error = FindArgumentError("24h", "Auto", null, series);

        // Assert
        Assert.NotNull(error);
        Assert.Contains("'Temperature'", error);
        Assert.Contains("'Pump'", error);
        Assert.Contains("second chart", error);
    }

    [Fact]
    public void WhenTheIntegralOfAPowerSharesAChartWithAnEnergyCounter_ThenThereIsNoError()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Line("Import", StateUnit.Watt, aggregation: "integral"),
            Line("Solar", StateUnit.WattHour, aggregation: HistoryAggregations.Delta)
        ];

        // Act
        var error = FindArgumentError("30d", "day", null, series);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenTheIntegralOfAPowerSharesAChartWithAPower_ThenTheErrorNamesWattHourAndWatt()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Line("Import", StateUnit.Watt, aggregation: HistoryAggregations.Integral),
            Line("Solar", StateUnit.Watt)
        ];

        // Act
        var error = FindArgumentError("30d", "day", null, series);

        // Assert
        Assert.Equal("Series 'Solar' (W) has another unit than 'Import' (Wh): show it in a second chart", error);
    }

    [Theory]
    [InlineData(StateUnit.Watt, HistoryAggregations.Integral)]
    [InlineData(StateUnit.DegreeCelsius, HistoryAggregations.TimeWeightedAverage)]
    public void WhenIntegralIsAsked_ThenItIsChosenOnlyForAUnitWithAnHourBasedCounterpart(StateUnit unit, string expected)
    {
        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(
            typeof(double), isBand: false, isCumulative: false, unit, isRaw: false, AllAggregations, "Integral");

        // Assert
        Assert.Equal(expected, aggregation);
    }

    [Fact]
    public void WhenIntegralIsAskedOfACounterInWattNextToAPower_ThenTheLinesShareTheUnit()
    {
        // Arrange - a counter offers no Integral, so it falls back to its reading in W.
        HistoryChartSeriesInfo[] series =
        [
            new("Meter", null, null, HistoryChartSeriesKind.Line, StateUnit.Watt, HasHistory: true, IsCumulative: true, HistoryAggregations.Integral),
            Line("Power", StateUnit.Watt)
        ];

        // Act
        var error = FindArgumentError("24h", "Auto", null, series);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenALineWithoutHistoryHasAnotherUnit_ThenThereIsNoError()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Line("Pump"), Line("Temperature", StateUnit.DegreeCelsius, hasHistory: false)];

        // Act
        var error = FindArgumentError("24h", "Auto", null, series);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("2w", "Auto", "Unknown range '2w': use a number of minutes, hours or days up to 365d, such as 30m, 48h or 7d")]
    [InlineData("24h", "2m", "Unknown bucket '2m'")]
    public void WhenRangeOrBucketIsUnknown_ThenTheErrorNamesTheValueAndTheChoices(string range, string bucket, string expectedStart)
    {
        // Act
        var error = FindArgumentError(range, bucket, null, []);

        // Assert
        Assert.NotNull(error);
        Assert.StartsWith(expectedStart, error);
    }

    [Theory]
    [InlineData("1h", "1s", "Bucket '1s' is too small for range '1h': use 10s or more, or Auto")]
    [InlineData("24h", "10s", "Bucket '10s' is too small for range '24h': use 5m or more, or Auto")]
    [InlineData("7d", "10m", "Bucket '10m' is too small for range '7d': use 15m or more, or Auto")]
    [InlineData("30D", "15M", "Bucket '15M' is too small for range '30D': use 1h or more, or Auto")]
    public void WhenAFixedBucketDividesTheRangeIntoMoreThanTheMaximumPoints_ThenTheErrorNamesTheSmallestBucketThatFits(
        string range, string bucket, string expected)
    {
        // Act
        var error = FindArgumentError(range, bucket, null, []);

        // Assert
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData("1h", "10s")]
    [InlineData("24h", "5m")]
    [InlineData("48h", "5m")]
    [InlineData("7d", "15m")]
    [InlineData("30d", "1h")]
    [InlineData("30d", "Raw")]
    [InlineData("30d", "Auto")]
    public void WhenTheBucketFitsTheRangeOrIsNotFixed_ThenThereIsNoError(string range, string bucket)
    {
        // Act
        var error = FindArgumentError(range, bucket, null, []);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void WhenTheHeightIsNotPositive_ThenTheErrorNamesIt(int height)
    {
        // Act
        var error = HistoryChartSeriesResolver.FindArgumentError("24h", "Auto", null, height, TimeSpan.FromMinutes(1), HistoryChartKind.Line, false, false, null, null, []);

        // Assert
        Assert.Equal($"Height must be above 0: {height}", error);
    }

    [Fact]
    public void WhenTheRefreshIntervalIsLongerThanADay_ThenTheErrorNamesItAndTheLongestInterval()
    {
        // Act
        var error = HistoryChartSeriesResolver.FindArgumentError("24h", "Auto", null, 300, TimeSpan.FromDays(60), HistoryChartKind.Line, false, false, null, null, []);

        // Assert
        Assert.Equal("RefreshInterval '60.00:00:00' is too long: use at most 1.00:00:00", error);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(0)]
    [InlineData(86400)]
    public void WhenTheRefreshIntervalIsAtMostADay_ThenThereIsNoError(int refreshIntervalSeconds)
    {
        // Act
        var error = HistoryChartSeriesResolver.FindArgumentError(
            "24h", "Auto", null, 1, TimeSpan.FromSeconds(refreshIntervalSeconds), HistoryChartKind.Line, false, false, null, null, []);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenRangeAndBucketAreKnownInAnotherCase_ThenThereIsNoError()
    {
        // Act
        var error = FindArgumentError("7D", "raw", null, []);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenTheAggregationOfTheChartIsUnknown_ThenTheErrorNamesTheValueAndTheChoices()
    {
        // Act
        var error = FindArgumentError("24h", "Auto", "Median", [Line("Pump", aggregation: "Median")]);

        // Assert
        Assert.Equal(
            "Unknown aggregation 'Median': use one of TimeWeightedAverage, Average, SampleAverage, Minimum, Maximum, Sum, " +
            "StandardDeviation, Last, First, Count, Delta, Integral",
            error);
    }

    [Fact]
    public void WhenTheAggregationOfASeriesIsUnknown_ThenTheErrorNamesTheSeries()
    {
        // Act
        var error = FindArgumentError(
            "24h", "Auto", "Maximum", [Line("Pump", aggregation: "Maximum"), Line("Fan", aggregation: "Mean")]);

        // Assert
        Assert.NotNull(error);
        Assert.StartsWith("Unknown aggregation 'Mean' of series 'Fan'", error);
    }

    [Theory]
    [InlineData("Delta")]
    [InlineData("delta")]
    public void WhenTheAggregationIsDelta_ThenThereIsNoError(string aggregation)
    {
        // Act
        var error = FindArgumentError("30d", "day", aggregation, [Line("Energy", aggregation: aggregation)]);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("maximum")]
    [InlineData("TIMEWEIGHTEDAVERAGE")]
    [InlineData("average")]
    public void WhenTheAggregationIsEmptyOrKnownInAnyCase_ThenThereIsNoError(string? aggregation)
    {
        // Act
        var error = FindArgumentError("24h", "Auto", aggregation, [Line("Pump", aggregation: aggregation)]);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenALineCountsSamplesNextToALineWithAUnit_ThenTheErrorCallsItACount()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Line("Temperature", StateUnit.DegreeCelsius),
            Line("Samples", StateUnit.DegreeCelsius, aggregation: "count")
        ];

        // Act
        var error = FindArgumentError("24h", "Auto", null, series);

        // Assert
        Assert.Equal("Series 'Samples' (count) has another unit than 'Temperature' (°C): show it in a second chart", error);
    }

    [Theory]
    [InlineData("Auto", StateUnit.Default)]
    [InlineData("Raw", StateUnit.DegreeCelsius)]
    public void WhenALineCountsSamplesInBucketsOrIsQueriedRaw_ThenItSharesTheChartWithLinesOfTheMatchingUnit(
        string bucket, StateUnit otherUnit)
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Line("Samples", StateUnit.DegreeCelsius, aggregation: HistoryAggregations.Count),
            Line("Other", otherUnit)
        ];

        // Act
        var error = FindArgumentError("24h", bucket, null, series);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(HistoryChartKind.Bar)]
    [InlineData(HistoryChartKind.StackedBar)]
    public void WhenABarKindHasARawBucket_ThenTheErrorSaysItNeedsABucket(HistoryChartKind kind)
    {
        // Act
        var error = FindArgumentError("24h", "Raw", "Delta", [Counter("Energy", "Delta")], kind);

        // Assert
        Assert.Equal($"Kind '{kind}' needs a bucket other than Raw: use Auto, a size or a calendar period, or Kind=Line", error);
    }

    [Fact]
    public void WhenABarKindHasALineThatShowsNoTotal_ThenTheErrorNamesTheSeriesAndItsAggregation()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Counter("Energy", "Delta"), Line("Speed", aggregation: "Maximum")];

        // Act
        var error = FindArgumentError("30d", "day", null, series, HistoryChartKind.StackedBar);

        // Assert
        Assert.Equal("Series 'Speed' shows Maximum, which Kind 'StackedBar' cannot draw: use Delta for a counter or Integral for a power, or Kind=Line", error);
    }

    [Fact]
    public void WhenABarKindHasDeltaOfANumberThatIsNoCounter_ThenTheErrorNamesTheSeries()
    {
        // Act
        var error = FindArgumentError("30d", "day", null, [Line("Speed", aggregation: "Delta")], HistoryChartKind.Bar);

        // Assert
        Assert.NotNull(error);
        Assert.StartsWith("Series 'Speed' shows ", error);
        Assert.Contains("Kind 'Bar' cannot draw", error);
    }

    [Fact]
    public void WhenABarKindHasAutomaticAggregation_ThenTheErrorSaysTheAutomaticOne()
    {
        // Act
        var error = FindArgumentError("30d", "day", null, [Line("Speed")], HistoryChartKind.Bar);

        // Assert
        Assert.Equal("Series 'Speed' shows the automatic aggregation, which Kind 'Bar' cannot draw: use Delta for a counter or Integral for a power, or Kind=Line", error);
    }

    [Theory]
    [InlineData(HistoryChartKind.Bar)]
    [InlineData(HistoryChartKind.StackedBar)]
    public void WhenABarKindHasOnlyTotals_ThenThereIsNoError(HistoryChartKind kind)
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Counter("Taken", "Delta"),
            Line("Power", StateUnit.Watt, aggregation: "Integral"),
            Band("Status")
        ];

        // Act
        var error = FindArgumentError("30d", "day", null, series, kind);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenTheKindIsUndefined_ThenTheErrorListsTheKinds()
    {
        // Act
        var error = FindArgumentError("24h", "Auto", null, [], (HistoryChartKind)42, showValues: true);

        // Assert
        Assert.Equal("Unknown kind '42': use one of Auto, Line, Area, Bar, StackedBar", error);
    }

    [Theory]
    [InlineData(HistoryChartKind.Line)]
    [InlineData(HistoryChartKind.Area)]
    public void WhenShowValuesIsSetForLines_ThenTheErrorSaysItNeedsBars(HistoryChartKind kind)
    {
        // Act
        var error = FindArgumentError("24h", "Auto", null, [], kind, showValues: true);

        // Assert
        Assert.Equal($"ShowValues needs Kind=Bar or Kind=StackedBar, not Kind={kind}", error);
    }

    [Fact]
    public void WhenShowValuesIsSetOnACompactChart_ThenTheErrorSaysCompactLeavesOutNumbers()
    {
        // Act
        var error = FindArgumentError(
            "30d", "day", null, [Counter("Energy", "Delta")], HistoryChartKind.Bar, showValues: true, isCompact: true);

        // Assert
        Assert.Equal("ShowValues does not apply to a Compact chart, which leaves out all numbers", error);
    }

    [Theory]
    [InlineData(0.0, 20.0)]
    [InlineData(-10.0, null)]
    [InlineData(null, -5.0)]
    [InlineData(null, null)]
    public void WhenTheAxisRangeIsFiniteAndOrdered_ThenThereIsNoError(double? axisMinimum, double? axisMaximum)
    {
        // Act
        var error = FindArgumentError("24h", "Auto", null, [Line("Load")], HistoryChartKind.Line, axisMinimum: axisMinimum, axisMaximum: axisMaximum);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(20.0, 20.0, "AxisMinimum 20 must be below AxisMaximum 20")]
    [InlineData(50.0, 20.5, "AxisMinimum 50 must be below AxisMaximum 20.5")]
    [InlineData(double.NaN, null, "AxisMinimum must be a finite number: NaN")]
    [InlineData(null, double.PositiveInfinity, "AxisMaximum must be a finite number: Infinity")]
    [InlineData(double.NegativeInfinity, 20.0, "AxisMinimum must be a finite number: -Infinity")]
    public void WhenTheAxisRangeIsNotFiniteOrNotOrdered_ThenTheErrorNamesIt(double? axisMinimum, double? axisMaximum, string expected)
    {
        // Act
        var error = FindArgumentError("24h", "Auto", null, [Line("Load")], HistoryChartKind.Line, axisMinimum: axisMinimum, axisMaximum: axisMaximum);

        // Assert
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(HistoryChartKind.Bar, "AxisMinimum below 0 does not apply to Kind=Bar, whose axis reaches down only to its lowest bar: use Kind=StackedBar or an AxisMinimum of 0 or more")]
    [InlineData(HistoryChartKind.Auto, "AxisMinimum below 0 does not apply to side-by-side bars, which Kind=Auto draws here: use Kind=StackedBar or an AxisMinimum of 0 or more")]
    public void WhenSideBySideBarsHaveAnAxisMinimumBelowZero_ThenTheErrorSuggestsStackedBars(HistoryChartKind kind, string expected)
    {
        // Act
        var error = FindArgumentError("30d", "day", null, [Counter("Energy", "Delta")], kind, axisMinimum: -1000);

        // Assert
        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(HistoryChartKind.StackedBar, -1000.0)]
    [InlineData(HistoryChartKind.Bar, 0.0)]
    [InlineData(HistoryChartKind.Line, -1000.0)]
    [InlineData(HistoryChartKind.Area, -1000.0)]
    public void WhenAnAxisMinimumBelowZeroIsNotOnSideBySideBars_ThenThereIsNoError(HistoryChartKind kind, double axisMinimum)
    {
        // Act
        var error = FindArgumentError("30d", "day", null, [Counter("Energy", "Delta")], kind, axisMinimum: axisMinimum, axisMaximum: 5000);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenSideBySideBarsHaveARawBucketAndAnAxisMinimumBelowZero_ThenTheErrorNamesTheBucket()
    {
        // Act - StackedBar, which the axis error suggests, needs a bucket other than Raw too.
        var error = FindArgumentError("24h", "Raw", null, [Counter("Energy", "Delta")], HistoryChartKind.Bar, axisMinimum: -1);

        // Assert
        Assert.Equal("Kind 'Bar' needs a bucket other than Raw: use Auto, a size or a calendar period, or Kind=Line", error);
    }

    [Fact]
    public void WhenSideBySideBarsHaveALineWithoutATotalAndAnAxisMinimumBelowZero_ThenTheErrorNamesTheLine()
    {
        // Act
        var error = FindArgumentError("30d", "day", null, [Line("Power", StateUnit.Watt)], HistoryChartKind.Bar, axisMinimum: -1);

        // Assert
        Assert.StartsWith("Series 'Power' shows ", error);
    }

    [Fact]
    public void WhenACompactChartHasAnAxisRange_ThenThereIsNoError()
    {
        // Act
        var error = FindArgumentError("24h", "Auto", null, [Line("Load")], HistoryChartKind.Line, isCompact: true, axisMinimum: 0, axisMaximum: 20);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenALineKindHasDeltaAndAnotherAggregation_ThenThereIsNoError()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Counter("Energy", "Delta"), Counter("Meter", "Last")];

        // Act
        var error = FindArgumentError("30d", "day", null, series, HistoryChartKind.Line);

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("day")]
    [InlineData("Auto")]
    [InlineData("1h")]
    public void WhenKindIsAutoAndEveryRecordedLineShowsATotal_ThenItDrawsBars(string bucket)
    {
        // Arrange - bands and lines without history do not count.
        HistoryChartSeriesInfo[] series =
        [
            Counter("Taken", "Delta"),
            Line("Power", StateUnit.Watt, aggregation: "Integral"),
            Band("Status"),
            Line("Speed", hasHistory: false, aggregation: "Maximum")
        ];

        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, bucket, series);

        // Assert
        Assert.Equal(HistoryChartKind.Bar, kind);
    }

    [Theory]
    [InlineData("Last")]
    [InlineData(null)]
    public void WhenKindIsAutoAndOneCounterShowsNoTotal_ThenItDrawsLines(string? aggregation)
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Counter("Taken", "Delta"), Counter("Meter", aggregation)];

        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "day", series);

        // Assert
        Assert.Equal(HistoryChartKind.Line, kind);
    }

    [Fact]
    public void WhenKindIsAutoAndDeltaIsAskedOfANumberThatIsNoCounter_ThenItDrawsLines()
    {
        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "day", [Line("Speed", aggregation: "Delta")]);

        // Assert
        Assert.Equal(HistoryChartKind.Line, kind);
    }

    [Theory]
    [InlineData("Raw")]
    [InlineData("2s")]
    public void WhenKindIsAutoAndTheBucketIsRawOrUnknown_ThenItDrawsLines(string bucket)
    {
        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, bucket, [Counter("Taken", "Delta")]);

        // Assert
        Assert.Equal(HistoryChartKind.Line, kind);
    }

    [Fact]
    public void WhenKindIsAutoAndThereIsNoRecordedLine_ThenItDrawsBars()
    {
        // Arrange - a series that is not loaded yet leads nowhere until it is.
        HistoryChartSeriesInfo[] series =
        [
            Band("Status"),
            Line("Speed", hasHistory: false, aggregation: "Maximum"),
            new("Gone", null, null, HistoryChartSeriesKind.Missing, StateUnit.Default, HasHistory: false, IsCumulative: false)
        ];

        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "day", series);

        // Assert
        Assert.Equal(HistoryChartKind.Bar, kind);
    }

    [Fact]
    public void WhenKindIsAutoAndIntegralIsAskedOfAUnitWithoutAnIntegral_ThenItDrawsLines()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Line("Temperature", StateUnit.DegreeCelsius, aggregation: "Integral")];

        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "day", series);

        // Assert
        Assert.Equal(HistoryChartKind.Line, kind);
    }

    [Fact]
    public void WhenKindIsAutoAndTheChartAsksForDeltaOfACounter_ThenItDrawsBars()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/Energy" });
        root.Chart!.Aggregation = "Delta";
        var series = Resolve(resolver, root.Chart);

        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(HistoryChartKind.Auto, "day", series);

        // Assert
        Assert.Equal(HistoryChartKind.Bar, kind);
    }

    [Theory]
    [InlineData(HistoryChartKind.Line)]
    [InlineData(HistoryChartKind.Area)]
    [InlineData(HistoryChartKind.Bar)]
    [InlineData(HistoryChartKind.StackedBar)]
    public void WhenTheKindIsNotAuto_ThenItIsKept(HistoryChartKind written)
    {
        // Act
        var kind = HistoryChartSeriesResolver.ResolveKind(written, "Raw", [Counter("Taken", "Delta"), Line("Speed")]);

        // Assert
        Assert.Equal(written, kind);
    }

    [Fact]
    public void WhenShowValuesIsSetAndKindAutoDrawsBars_ThenThereIsNoError()
    {
        // Act
        var error = FindArgumentError("30d", "day", "Delta", [Counter("Energy", "Delta")], HistoryChartKind.Auto, showValues: true);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenShowValuesIsSetAndKindAutoHasOnlyMissingOrUnrecordedSeries_ThenThereIsNoError()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            new("Gone", null, null, HistoryChartSeriesKind.Missing, StateUnit.Default, HasHistory: false, IsCumulative: false),
            Line("Speed", hasHistory: false)
        ];

        // Act
        var error = FindArgumentError("30d", "day", null, series, HistoryChartKind.Auto, showValues: true);

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public void WhenShowValuesIsSetAndKindAutoHasARawBucketAndNoRecordedLine_ThenTheErrorSaysAutoDrawsLines()
    {
        // Act
        var error = FindArgumentError("24h", "Raw", null, [Line("Speed", hasHistory: false)], HistoryChartKind.Auto, showValues: true);

        // Assert
        Assert.Equal(
            "ShowValues needs bars, and Kind=Auto draws lines: use Delta for a counter or Integral for a power on every line, and a bucket other than Raw",
            error);
    }

    [Theory]
    [InlineData("day", "Maximum")]
    [InlineData("Raw", "Delta")]
    public void WhenShowValuesIsSetAndKindAutoDrawsLines_ThenTheErrorSaysAutoDrawsLines(string bucket, string aggregation)
    {
        // Act
        var error = FindArgumentError("30d", bucket, null, [Counter("Energy", aggregation)], HistoryChartKind.Auto, showValues: true);

        // Assert
        Assert.Equal(
            "ShowValues needs bars, and Kind=Auto draws lines: use Delta for a counter or Integral for a power on every line, and a bucket other than Raw",
            error);
    }

    [Fact]
    public void WhenSeriesPropertyIsHistorizableObject_ThenItIsNotChartable()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/Location" });

        // Act
        var series = Resolve(resolver, root.Chart!);

        // Assert
        var entry = Assert.Single(series);
        Assert.Equal(HistoryChartSeriesKind.NotChartable, entry.Kind);
        Assert.True(entry.HasHistory);
        Assert.Equal("not chartable", entry.Note);
    }

    [Fact]
    public void WhenHistorizableObjectIsNotHistorized_ThenNoHistoryRecorded()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/ParkedLocation" });

        // Act
        var series = Resolve(resolver, root.Chart!);

        // Assert
        var entry = Assert.Single(series);
        Assert.False(entry.HasHistory);
        Assert.Equal("no history recorded", entry.Note);
    }

    [Fact]
    public void WhenAValueOfAnotherPropertyChanges_ThenTheValuesOfTheSeriesAreUnchanged()
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Temperature" },
            new HistoryChartSeries { Path = "/IsOn" },
            new HistoryChartSeries { Path = "/Unknown" });
        var series = Resolve(resolver, root.Chart!);
        var values = new object?[series.Count];
        HistoryChartSeriesResolver.UpdateValues(series, values);

        // Act
        root.Energy = 5;
        root.NotRecorded = 7;
        var isChanged = HistoryChartSeriesResolver.UpdateValues(series, values);

        // Assert
        Assert.False(isChanged);
        Assert.Equal([0d, false, null], values);
    }

    [Fact]
    public void WhenAValueOfASeriesChanges_ThenTheValuesChangeOnce()
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Temperature" },
            new HistoryChartSeries { Path = "/IsOn" });
        var series = Resolve(resolver, root.Chart!);
        var values = new object?[series.Count];
        HistoryChartSeriesResolver.UpdateValues(series, values);

        // Act
        root.IsOn = true;
        var isChanged = HistoryChartSeriesResolver.UpdateValues(series, values);
        var isChangedAgain = HistoryChartSeriesResolver.UpdateValues(series, values);

        // Assert
        Assert.True(isChanged);
        Assert.False(isChangedAgain);
        Assert.Equal([0d, true], values);
    }

    [Fact]
    public void WhenLineColorsAreAssigned_ThenOnlyChartedLinesTakeTheNextColorOrTheirOwn()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Line("A"),
            Band("B"),
            Line("C", color: "#123456"),
            Line("D", hasHistory: false),
            Line("E")
        ];

        // Act
        var colors = HistoryChartSeriesResolver.AssignLineColors(series);

        // Assert
        Assert.Equal(["#2979FF", null, "#123456", null, "#F6A609"], colors.AsEnumerable());
    }

    [Theory]
    [InlineData("#abc")]
    [InlineData("#ABCD")]
    [InlineData("#E4572E")]
    [InlineData("#E4572E80")]
    [InlineData("teal")]
    [InlineData("rgb(228, 87, 46)")]
    [InlineData("rgba(228 87 46 / 50%)")]
    [InlineData("hsl(12, 76%, 54%)")]
    [InlineData("hsla(12.5, 76%, 54%, 0.5)")]
    public void WhenALineAsksForAPlainColor_ThenItKeepsIt(string color)
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Line("A", color: color)];

        // Act
        var colors = HistoryChartSeriesResolver.AssignLineColors(series);

        // Assert
        Assert.Equal(color, colors[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("url(https://example.com/x)")]
    [InlineData("red;background:url(x)")]
    [InlineData("expression(alert(1))")]
    [InlineData("#12345")]
    [InlineData("var(--x)")]
    [InlineData("rgb(1, 2, 3); background:url(x)")]
    [InlineData("red\n")]
    public void WhenALineAsksForAnythingButAPlainColor_ThenItTakesThePaletteColor(string color)
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Line("A"), Line("B", color: color)];

        // Act
        var colors = HistoryChartSeriesResolver.AssignLineColors(series);

        // Assert
        Assert.Equal(HistoryChartPalette.GetLineColor(1), colors[1]);
    }

    [Fact]
    public void WhenTheFirstRecordedLineIsSearched_ThenBandsMissingSeriesAndLinesWithoutHistoryAreSkipped()
    {
        // Arrange
        HistoryChartSeriesInfo[] series =
        [
            Band("Status"),
            new("Gone", null, null, HistoryChartSeriesKind.Missing, StateUnit.Default, HasHistory: false, IsCumulative: false),
            Line("Unrecorded", hasHistory: false),
            Line("Fan"),
            Line("Pump")
        ];

        // Act
        var index = HistoryChartSeriesResolver.FindFirstRecordedLine(series);

        // Assert
        Assert.Equal(3, index);
    }

    [Fact]
    public void WhenAChartHasNoRecordedLine_ThenNoLineIsFound()
    {
        // Arrange
        HistoryChartSeriesInfo[] series = [Band("Status"), Line("Unrecorded", hasHistory: false)];

        // Act
        var index = HistoryChartSeriesResolver.FindFirstRecordedLine(series);

        // Assert
        Assert.Equal(-1, index);
    }

    [Theory]
    [InlineData(typeof(double), false, false, false, HistoryAggregations.TimeWeightedAverage)]
    [InlineData(typeof(int), false, false, true, HistoryAggregations.Last)]
    [InlineData(typeof(bool), true, false, false, HistoryAggregations.Last)]
    [InlineData(typeof(double), false, true, false, HistoryAggregations.Last)]
    public void WhenAnAggregationIsChosen_ThenLinesAverageAndEverythingElseTakesTheLastValue(
        Type propertyType, bool isBand, bool isCumulative, bool isRaw, string expected)
    {
        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(propertyType, isBand, isCumulative, StateUnit.Default, isRaw, AllAggregations);

        // Assert
        Assert.Equal(expected, aggregation);
    }

    [Theory]
    [InlineData(typeof(double), false, false, false, "maximum", HistoryAggregations.Maximum)]
    [InlineData(typeof(double), false, false, false, "", HistoryAggregations.TimeWeightedAverage)]
    [InlineData(typeof(double), false, true, false, HistoryAggregations.Sum, HistoryAggregations.Last)]
    [InlineData(typeof(double), false, true, false, HistoryAggregations.Maximum, HistoryAggregations.Maximum)]
    [InlineData(typeof(double), true, false, false, HistoryAggregations.Maximum, HistoryAggregations.Last)]
    [InlineData(typeof(double), false, false, true, HistoryAggregations.Maximum, HistoryAggregations.Last)]
    [InlineData(typeof(double), false, true, false, "delta", HistoryAggregations.Delta)]
    [InlineData(typeof(double), false, true, true, HistoryAggregations.Delta, HistoryAggregations.Last)]
    public void WhenAnAggregationIsRequested_ThenALineTakesItWhenOfferedAndBandsAndRawQueriesTakeTheLastValue(
        Type propertyType, bool isBand, bool isCumulative, bool isRaw, string requested, string expected)
    {
        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(
            propertyType, isBand, isCumulative, StateUnit.Default, isRaw, AllAggregations, requested);

        // Assert
        Assert.Equal(expected, aggregation);
    }

    [Fact]
    public void WhenNoStoreOffersTheRequestedAggregation_ThenALineFallsBackAndItsNoteSaysSo()
    {
        // Arrange
        var storeAggregations = new HashSet<string>(StringComparer.Ordinal) { HistoryAggregations.TimeWeightedAverage };
        var series = Line("Pump", aggregation: "sum");

        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(
            typeof(double), false, false, StateUnit.Default, false, storeAggregations, series.Aggregation);
        var note = HistoryChartSeriesResolver.GetAggregationNote(series, isRaw: false, aggregation);

        // Assert
        Assert.Equal(HistoryAggregations.TimeWeightedAverage, aggregation);
        Assert.Equal("Sum not available, shows Average", note);
    }

    [Fact]
    public void WhenAPropertyThatIsNoCounterAsksForDelta_ThenItFallsBackAndItsNoteSaysSo()
    {
        // Arrange
        var series = Line("Power", aggregation: "Delta");

        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(
            typeof(double), false, isCumulative: false, StateUnit.Default, false, AllAggregations, series.Aggregation);
        var note = HistoryChartSeriesResolver.GetAggregationNote(series, isRaw: false, aggregation);

        // Assert
        Assert.Equal(HistoryAggregations.TimeWeightedAverage, aggregation);
        Assert.Equal("Delta not available, shows Average", note);
    }

    [Theory]
    [InlineData(false, "maximum", false, HistoryAggregations.Maximum)]
    [InlineData(false, "average", false, HistoryAggregations.TimeWeightedAverage)]
    [InlineData(false, "maximum", true, HistoryAggregations.Last)]
    [InlineData(true, "maximum", false, HistoryAggregations.Last)]
    [InlineData(false, null, false, HistoryAggregations.TimeWeightedAverage)]
    public void WhenTheRequestedAggregationIsShownOrDoesNotApply_ThenThereIsNoNote(
        bool isBand, string? requested, bool isRaw, string chosen)
    {
        // Arrange
        var kind = isBand ? HistoryChartSeriesKind.Band : HistoryChartSeriesKind.Line;
        var series = new HistoryChartSeriesInfo("Pump", null, null, kind, StateUnit.Default, true, false, requested);

        // Act
        var note = HistoryChartSeriesResolver.GetAggregationNote(series, isRaw, chosen);

        // Assert
        Assert.Null(note);
    }

    [Theory]
    [InlineData(null, false, false, null)]
    [InlineData("Sum not available, shows Last", false, false, "Sum not available, shows Last")]
    [InlineData(null, true, true, "oldest samples not shown")]
    [InlineData(null, true, false, "oldest intervals not shown")]
    [InlineData("Sum not available, shows Last", true, false, "Sum not available, shows Last; oldest intervals not shown")]
    public void WhenTheQueryNoteIsBuilt_ThenItNamesTheAggregationAndTheTruncation(
        string? aggregationNote, bool isTruncated, bool isRaw, string? expected)
    {
        // Act
        var note = HistoryChartSeriesResolver.GetQueryNote(aggregationNote, isTruncated, isRaw);

        // Assert
        Assert.Equal(expected, note);
    }

    [Fact]
    public void WhenTheChartOrASeriesSetsAnAggregation_ThenTheSeriesAsksForItsOwnOrElseTheOneOfTheChart()
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Temperature" },
            new HistoryChartSeries { Path = "/Temperature", Aggregation = "Minimum" },
            new HistoryChartSeries { Path = "/Temperature", Aggregation = "" });
        root.Chart!.Aggregation = "Maximum";

        // Act
        var series = Resolve(resolver, root.Chart);

        // Assert
        Assert.Equal(["Maximum", "Minimum", "Maximum"], series.Select(entry => entry.Aggregation));
    }

    [Fact]
    public void WhenTheDialogSettingsOfALineAreBuilt_ThenTheyHoldTheRangeTheBucketAndTheAggregationOfTheChart()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/Temperature", Aggregation = "maximum" });
        var series = Resolve(resolver, root.Chart!)[0];

        // Act
        var settings = HistoryChartSeriesResolver.GetDialogSettings(series, "6h", "10m");

        // Assert
        PropertyHistoryChartModel.TryGetPeriod("10m", out var period);
        Assert.Equal(new PropertyHistoryDialogSettings(TimeSpan.FromHours(6), period, "maximum"), settings);
    }

    [Fact]
    public void WhenTheDialogSettingsOfALineWithoutAnAggregationAreBuilt_ThenTheDialogChoosesItsDefault()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/Temperature", Aggregation = "" });
        var series = Resolve(resolver, root.Chart!)[0];

        // Act
        var settings = HistoryChartSeriesResolver.GetDialogSettings(series, "24h", "Raw");

        // Assert
        Assert.True(settings.Period!.Value.IsRaw);
        Assert.Null(settings.Aggregation);
    }

    [Fact]
    public void WhenTheDialogSettingsOfABandAreBuilt_ThenTheyHoldOnlyTheRange()
    {
        // Arrange
        var (resolver, root) = CreateGraph(new HistoryChartSeries { Path = "/IsOn", Aggregation = "Count" });
        var series = Resolve(resolver, root.Chart!)[0];

        // Act
        var settings = HistoryChartSeriesResolver.GetDialogSettings(series, "7d", "10m");

        // Assert
        Assert.Equal(new PropertyHistoryDialogSettings(TimeSpan.FromDays(7)), settings);
    }

    [Fact]
    public void WhenNoStoreAverages_ThenALineTakesTheLastValue()
    {
        // Arrange
        var onlyLast = new HashSet<string>(StringComparer.Ordinal) { HistoryAggregations.Last };

        // Act
        var aggregation = HistoryChartSeriesResolver.ChooseAggregation(typeof(double), false, false, StateUnit.Default, false, onlyLast);

        // Assert
        Assert.Equal(HistoryAggregations.Last, aggregation);
    }

    [Fact]
    public void WhenASeriesLeadsNowhereOrIsNotRecorded_ThenItsNoteSaysSo()
    {
        // Arrange
        var missing = new HistoryChartSeriesInfo("A", null, null, HistoryChartSeriesKind.Missing, StateUnit.Default, false, false);
        var notRecorded = Line("B", hasHistory: false);
        var recorded = Line("C");

        // Act & Assert
        Assert.Equal("not found", missing.Note);
        Assert.Equal("no history recorded", notRecorded.Note);
        Assert.Null(recorded.Note);
    }

    [Fact]
    public void WhenSeriesAreResolved_ThenNumbersAreLinesStatesAreBandsAndUnknownPathsAreMissing()
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Temperature" },
            new HistoryChartSeries { Path = "/IsOn", Label = "Power", Color = "#123456" },
            new HistoryChartSeries { Path = "/Energy" },
            new HistoryChartSeries { Path = "/NotRecorded" },
            new HistoryChartSeries { Path = "/Unknown" },
            new HistoryChartSeries());

        // Act
        var series = Resolve(resolver, root.Chart!);

        // Assert
        Assert.Equal(
            [
                ("Water temperature", HistoryChartSeriesKind.Line, StateUnit.DegreeCelsius, true, false),
                ("Power", HistoryChartSeriesKind.Band, StateUnit.Default, true, false),
                ("Energy", HistoryChartSeriesKind.Line, StateUnit.Default, true, true),
                ("NotRecorded", HistoryChartSeriesKind.Line, StateUnit.Default, false, false),
                ("/Unknown", HistoryChartSeriesKind.Missing, StateUnit.Default, false, false),
                ("", HistoryChartSeriesKind.Missing, StateUnit.Default, false, false)
            ],
            series.Select(entry => (entry.Label, entry.Kind, entry.Unit, entry.HasHistory, entry.IsCumulative)));
        Assert.Equal("#123456", series[1].Color);
        Assert.Same(root, series[0].Property!.Subject);
        Assert.Null(series[4].Property);
    }

    [Fact]
    public void WhenAStringAnEnumOrADiscreteNumberIsResolved_ThenItIsABand()
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Status" },
            new HistoryChartSeries { Path = "/Mode" },
            new HistoryChartSeries { Path = "/Level" });

        // Act
        var series = Resolve(resolver, root.Chart!);

        // Assert
        Assert.All(series, entry => Assert.Equal(HistoryChartSeriesKind.Band, entry.Kind));
        Assert.All(series, entry => Assert.True(entry.HasHistory));
    }

    [Fact]
    public void WhenAPathIsRelativeToTheScopeOfTheChart_ThenItResolvesFromThatScope()
    {
        // Arrange
        var (resolver, root) = CreateGraph();
        var chart = new HistoryChart { Series = [new HistoryChartSeries { Path = "../Temperature" }] };
        root.Page = new ChartPageSubject { Chart = chart };

        // Act
        var series = Resolve(resolver, chart);

        // Assert
        var entry = Assert.Single(series);
        Assert.Equal(HistoryChartSeriesKind.Line, entry.Kind);
        Assert.Same(root, entry.Property!.Subject);
        Assert.Equal(nameof(ChartTargetSubject.Temperature), entry.Property.Name);
    }

    [Fact]
    public async Task WhenTheHistoryPathIsBuilt_ThenItIsThePathTheRecorderWrites()
    {
        // Arrange
        var (resolver, root) = CreateGraph();
        root.Child = new ChartTargetSubject();
        RegisteredSubjectProperty[] properties =
        [
            root.TryGetRegisteredSubject()!.TryGetProperty(nameof(ChartTargetSubject.Temperature))!,
            root.Child.TryGetRegisteredSubject()!.TryGetProperty(nameof(ChartTargetSubject.Temperature))!
        ];
        var engine = new PathRecordingEngine();
        var recorder = new HistoryChangeRecorder(engine, resolver, NullLogger.Instance);
        var changes = properties
            .Select(property => SubjectPropertyChange.Create(
                property.Reference, ChangeOrigin.Local, DateTimeOffset.UnixEpoch, null, 0.0, 1.0))
            .ToArray();

        // Act
        var paths = properties.Select(property => property.GetHistoryPath(resolver)).ToArray();
        await recorder.RecordBatch(changes);

        // Assert
        Assert.Equal(engine.Paths, paths);
        Assert.Equal("/Child/Temperature", paths[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheUserMayNotReadTheValueOrItsHistory_ThenTheSeriesIsMissing(bool refusesHistoryOnly)
    {
        // Arrange
        var (resolver, root) = CreateGraph(
            new HistoryChartSeries { Path = "/Temperature" },
            new HistoryChartSeries { Path = "/IsOn" });
        var temperature = root.TryGetRegisteredSubject()!.TryGetProperty(nameof(ChartTargetSubject.Temperature))!;
        var permissions = new TestUserPermissions();
        (refusesHistoryOnly ? permissions.CannotReadHistory : permissions.CannotRead).Add(temperature);

        // Act
        var series = HistoryChartSeriesResolver.Resolve(
            resolver, root.Chart!.Series, root.Chart.Series.Select(HistoryChartSeriesConfiguration.Read).ToArray(), null, permissions);

        // Assert
        Assert.Equal(HistoryChartSeriesKind.Missing, series[0].Kind);
        Assert.Null(series[0].Property);
        Assert.Equal("/Temperature", series[0].Label);
        Assert.Equal(HistoryChartSeriesKind.Band, series[1].Kind);
    }

    private static (SubjectPathResolver Resolver, ChartTargetSubject Root) CreateGraph(params HistoryChartSeries[] series)
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

        var root = new ChartTargetSubject(context) { Chart = new HistoryChart { Series = series } };
        return (new SubjectPathResolver(context, () => root), root);
    }

    private sealed class PathRecordingEngine : IHistoryRecorder
    {
        public List<string> Paths { get; } = [];

        public bool TryRecord(string propertyPath, DateTimeOffset timestamp, object? value, Type propertyType)
        {
            Paths.Add(propertyPath);
            return true;
        }

        public bool TryRecordCorrection(string propertyPath, DateTimeOffset timestamp, object? value, Type propertyType) =>
            TryRecord(propertyPath, timestamp, value, propertyType);

        public void RecordMove(DateTimeOffset timestamp, string fromPath, string toPath)
        {
        }
    }

    [Theory]
    [InlineData("Maximum", true)]
    [InlineData("Average", true)]
    [InlineData("Delta", true)]
    [InlineData("Last", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void WhenALineAsksForAnAggregation_ThenOnlyAnExplicitOneOtherThanLastRequestsTheNewestBucket(string? aggregation, bool expected)
    {
        // Arrange
        var series = Line("Level", StateUnit.Percent, aggregation: aggregation);

        // Act
        var requests = HistoryChartSeriesResolver.RequestsNewestBucket(series, isRaw: false);

        // Assert
        Assert.Equal(expected, requests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("Delta", true)]
    public void WhenACounterAsksForAnAggregation_ThenOnlyAnExplicitOneRequestsTheNewestBucket(string? aggregation, bool expected)
    {
        // Arrange
        var series = Counter("Energy", aggregation);

        // Act
        var requests = HistoryChartSeriesResolver.RequestsNewestBucket(series, isRaw: false);

        // Assert
        Assert.Equal(expected, requests);
    }

    [Fact]
    public void WhenTheLinesAreRaw_ThenNoneRequestsTheNewestBucket()
    {
        // Act
        var requests = HistoryChartSeriesResolver.RequestsNewestBucket(Line("Level", aggregation: "Maximum"), isRaw: true);

        // Assert
        Assert.False(requests);
    }

    [Fact]
    public void WhenASeriesIsABandOrHasNoHistory_ThenItDoesNotRequestTheNewestBucket()
    {
        // Act
        var band = HistoryChartSeriesResolver.RequestsNewestBucket(Band("Status"), isRaw: false);
        var unrecorded = HistoryChartSeriesResolver.RequestsNewestBucket(Line("Level", hasHistory: false, aggregation: "Maximum"), isRaw: false);

        // Assert
        Assert.False(band);
        Assert.False(unrecorded);
    }

    [Theory]
    [InlineData("Sum", HistoryAggregations.Last, false)]
    [InlineData("Delta", HistoryAggregations.TimeWeightedAverage, true)]
    [InlineData(null, HistoryAggregations.TimeWeightedAverage, false)]
    [InlineData(null, HistoryAggregations.Last, false)]
    public void WhenTheQueryChoseAnAggregation_ThenOnlyAnExplicitRequestThatIsNotShownAsLastShowsTheNewestBucket(
        string? requested, string chosen, bool expected)
    {
        // Arrange
        var series = Line("Level", aggregation: requested);

        // Act
        var shows = HistoryChartSeriesResolver.ShowsNewestBucket(series, isRaw: false, chosen);

        // Assert
        Assert.Equal(expected, shows);
    }

    [Theory]
    [InlineData(12_500d, StateUnit.Watt, HistoryAggregations.Integral, "12.5 kWh")]
    [InlineData(850d, StateUnit.WattHour, HistoryAggregations.Delta, "850 Wh")]
    [InlineData(0.438d, StateUnit.Percent, HistoryAggregations.Maximum, "43.8%")]
    [InlineData(3d, StateUnit.Percent, HistoryAggregations.Count, "3")]
    [InlineData(21.456d, StateUnit.Default, HistoryAggregations.TimeWeightedAverage, "21.46")]
    [InlineData(null, StateUnit.Watt, HistoryAggregations.Maximum, HistoryChartSeriesResolver.MissingValue)]
    [InlineData(double.NaN, StateUnit.Watt, HistoryAggregations.Maximum, HistoryChartSeriesResolver.MissingValue)]
    public void WhenABucketValueIsFormatted_ThenItIsShownInTheUnitOfThePoints(
        double? value, StateUnit unit, string aggregation, string expected)
    {
        // Act
        var text = HistoryChartSeriesResolver.FormatBucketValue(value, unit, aggregation);

        // Assert
        Assert.Equal(expected, text);
    }

    [Fact]
    public void WhenABucketValueIsBeyondADecimal_ThenItIsShownWithoutAUnitAsALiveValueWouldBe()
    {
        // Act
        var text = HistoryChartSeriesResolver.FormatBucketValue(1e30, StateUnit.Watt, HistoryAggregations.Maximum);

        // Assert
        Assert.Equal(StateUnitExtensions.FormatDisplayValue(1e30), text);
    }
}
