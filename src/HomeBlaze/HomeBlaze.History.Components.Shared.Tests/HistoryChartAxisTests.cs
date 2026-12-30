using System.Globalization;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Components.Shared;
using Xunit;

namespace HomeBlaze.History.Components.Shared.Tests;

public class HistoryChartAxisTests
{
    // As the chart counts its labels: from the step at or below the minimum to the step at or above the maximum.
    private static int CountLabels(double minimum, double maximum, HistoryChartValueAxis axis)
    {
        var (lowest, highest) = GetBounds(minimum, maximum, axis);
        return (int)((highest - lowest) / axis.Step) + 1;
    }

    // As the chart bounds its axis: the lowest and the highest label.
    private static (double Lowest, double Highest) GetBounds(double minimum, double maximum, HistoryChartValueAxis axis)
    {
        if (axis.IncludesZero)
        {
            minimum = Math.Min(minimum, 0);
            maximum = Math.Max(maximum, 0);
        }

        if (axis.SuggestedMinimum is { } suggestedMinimum)
        {
            minimum = Math.Min(minimum, suggestedMinimum);
        }

        if (axis.SuggestedMaximum is { } suggested)
        {
            maximum = Math.Max(maximum, suggested);
        }

        return (Math.Floor(minimum / axis.Step) * axis.Step, Math.Ceiling(maximum / axis.Step) * axis.Step);
    }

    [Theory]
    [InlineData(300, 5)]
    [InlineData(184, 3)]
    [InlineData(600, 10)]
    [InlineData(80, 2)]
    [InlineData(0, 2)]
    [InlineData(double.NaN, 2)]
    public void WhenLinesHaveAHeight_ThenAboutOneValueLabelFitsPer55Pixels(double height, int expected)
    {
        // Act
        var count = HistoryChartAxis.GetValueLabelCount(height);

        // Assert
        Assert.Equal(expected, count);
    }

    [Theory]
    [InlineData(0, 1200, 300, 500)]
    [InlineData(0, 1200, 184, 1000)]
    [InlineData(1020, 1200, 300, 50)]
    [InlineData(720, 1200, 300, 200)]
    [InlineData(40.2, 46.7, 300, 2)]
    [InlineData(-15, 25, 300, 20)]
    [InlineData(-80, -20, 300, 20)]
    [InlineData(0, 2_500_000, 300, 1_000_000)]
    [InlineData(0, 1, 300, 1)]
    [InlineData(0.5, 0.501, 300, 1)]
    public void WhenValuesSpanARange_ThenTheStepIsTheSmallestNiceStepWhoseLabelsFit(
        double minimum, double maximum, double height, int expectedStep)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(minimum, maximum, height);

        // Assert
        Assert.Equal(expectedStep, axis.Step);
        Assert.False(axis.IncludesZero);
        Assert.Null(axis.SuggestedMaximum);
        Assert.InRange(CountLabels(minimum, maximum, axis), 2, HistoryChartAxis.GetValueLabelCount(height));
    }

    [Theory]
    [InlineData(-9000, 9500, 155, 10_000)]
    [InlineData(-10, 9500, 155, 10_000)]
    [InlineData(-15, 25, 80, 25)]
    public void WhenLowLinesCrossZero_ThenTheAxisHasALabelBelowAtAndAboveZero(double minimum, double maximum, double height, int expectedStep)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(minimum, maximum, height);

        // Assert
        Assert.Equal(expectedStep, axis.Step);
        Assert.Equal(3, CountLabels(minimum, maximum, axis));
    }

    [Fact]
    public void WhenRangesGrow_ThenEveryStepIsOneTwoTwoAndAHalfOrFiveTimesAPowerOfTen()
    {
        // Arrange
        var steps = new SortedSet<int>();

        // Act
        for (var maximum = 1.0; maximum <= 4000; maximum *= 1.1)
        {
            steps.Add(HistoryChartAxis.GetValueAxis(0, maximum, 300).Step);
        }

        // Assert
        Assert.Equal([1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000], steps);
    }

    [Theory]
    [InlineData(1200)]
    [InlineData(45.6)]
    [InlineData(-30)]
    public void WhenTheValueIsConstant_ThenTheAxisReachesToZero(double value)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(value, value, 300);

        // Assert
        Assert.True(axis.IncludesZero);
        Assert.Null(axis.SuggestedMaximum);
        Assert.InRange(CountLabels(value, value, axis), 2, 5);
    }

    [Fact]
    public void WhenTheValueIsConstantlyZero_ThenTheAxisReachesToOne()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(0, 0, 300);

        // Assert
        Assert.Equal(new HistoryChartValueAxis(1, true, null, 1), axis);
        Assert.Equal(2, CountLabels(0, 0, axis));
    }

    [Theory]
    [InlineData(0.23, 23)]
    [InlineData(0.57, 57)]
    [InlineData(1.2, 120)]
    [InlineData(-0.5, -50)]
    [InlineData(0.123456, 12.3456)]
    public void WhenAFractionIsDrawnInPercent_ThenItIsTimesHundredWithoutBinaryError(double fraction, double expected)
    {
        // Act
        var percent = HistoryChartAxis.ToPercent(fraction);

        // Assert
        Assert.Equal(expected, percent);
    }

    [Theory]
    [InlineData(0.23, 0.8, 300, 0, 100)]
    [InlineData(0.23, 0.8, 184, 0, 100)]
    [InlineData(0.5, 0.5, 300, 0, 100)]
    [InlineData(0.2, 1.2, 300, 0, 150)]
    [InlineData(-0.5, 0.8, 300, -50, 100)]
    public void WhenLinesAreInPercent_ThenTheAxisRunsFromZeroToHundredAndGrowsOnlyWhereTheValuesLeaveIt(
        double minimumFraction, double maximumFraction, double height, double expectedLowest, double expectedHighest)
    {
        // Arrange
        var minimum = minimumFraction * 100;
        var maximum = maximumFraction * 100;

        // Act
        var axis = HistoryChartAxis.GetPercentValueAxis(minimum, maximum, height);

        // Assert
        Assert.Equal((expectedLowest, expectedHighest), GetBounds(minimum, maximum, axis));
        Assert.InRange(CountLabels(minimum, maximum, axis), 2, HistoryChartAxis.GetValueLabelCount(height));
    }

    [Fact]
    public void WhenTheValuesLieInsideTheRequestedRange_ThenTheAxisSpansTheRequestedRange()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(12, 18, 300, 0, 40);

        // Assert
        Assert.Equal((0, 40), GetBounds(12, 18, axis));
        Assert.Equal(0, axis.SuggestedMinimum);
        Assert.Equal(40, axis.SuggestedMaximum);
        Assert.False(axis.IncludesZero);
        Assert.InRange(CountLabels(12, 18, axis), 2, HistoryChartAxis.GetValueLabelCount(300));
    }

    [Fact]
    public void WhenAValueLiesAboveTheRequestedMaximum_ThenTheAxisGrowsToHoldIt()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(5, 55, 300, 0, 40);

        // Assert
        Assert.Equal((0, 60), GetBounds(5, 55, axis));
        Assert.Null(axis.SuggestedMaximum);
    }

    [Fact]
    public void WhenAValueLiesBelowTheRequestedMinimum_ThenTheAxisGrowsToHoldIt()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(-25, 30, 300, -10, 40);

        // Assert
        Assert.Equal((-40, 40), GetBounds(-25, 30, axis));
        Assert.Null(axis.SuggestedMinimum);
    }

    [Theory]
    [InlineData(null, 40.0, 10, 40)]
    [InlineData(0.0, null, 0, 20)]
    public void WhenOnlyOneEndIsRequested_ThenTheOtherEndFollowsTheValues(
        double? axisMinimum, double? axisMaximum, double expectedLowest, double expectedHighest)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(12, 18, 300, axisMinimum, axisMaximum);

        // Assert
        Assert.Equal((expectedLowest, expectedHighest), GetBounds(12, 18, axis));
    }

    [Theory]
    [InlineData(double.NaN, double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity, double.NaN)]
    public void WhenARequestedEndIsNotFinite_ThenItCountsAsNone(double axisMinimum, double axisMaximum)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(12, 18, 300, axisMinimum, axisMaximum);

        // Assert
        Assert.Equal(HistoryChartAxis.GetValueAxis(12, 18, 300), axis);
    }

    [Fact]
    public void WhenAPercentChartRequestsAMaximumOfTwenty_ThenValuesOfThreeAndElevenPercentAreDrawnFromZeroToTwenty()
    {
        // Act
        var axis = HistoryChartAxis.GetPercentValueAxis(3, 11, 300, null, 20);

        // Assert
        Assert.Equal((0, 20), GetBounds(3, 11, axis));
        Assert.True(axis.IncludesZero);
    }

    [Fact]
    public void WhenAPercentChartRequestsOnlyAMinimum_ThenItReachesUpToHundred()
    {
        // Act
        var axis = HistoryChartAxis.GetPercentValueAxis(53, 61, 300, 50, null);

        // Assert
        Assert.Equal((40, 100), GetBounds(53, 61, axis));
        Assert.False(axis.IncludesZero);
        Assert.Equal(50, axis.SuggestedMinimum);
    }

    [Fact]
    public void WhenBarsRequestAMinimumAboveZero_ThenTheAxisStillStartsAtZero()
    {
        // Act - the range of bars and stacks always includes zero, see GetStackRange.
        var axis = HistoryChartAxis.GetValueAxis(0, 800, 300, 500, 2000);

        // Assert
        Assert.Equal((0, 2000), GetBounds(0, 800, axis));
        Assert.Null(axis.SuggestedMinimum);
    }

    [Fact]
    public void WhenStacksRequestAMinimumBelowTheirLowestStack_ThenTheAxisGrowsDownToIt()
    {
        // Arrange
        double[][] seriesValues = [[300, -200], [500, -100]];
        var (minimum, maximum) = HistoryChartAxis.GetStackRange(seriesValues);

        // Act
        var axis = HistoryChartAxis.GetValueAxis(minimum, maximum, 300, -1000, 500);

        // Assert
        Assert.Equal((-1000, 1000), GetBounds(minimum, maximum, axis));
        Assert.Equal(-1000, axis.SuggestedMinimum);
        Assert.Null(axis.SuggestedMaximum);
    }

    [Fact]
    public void WhenAreasRequestARangeAboveZero_ThenTheAxisStillIncludesZero()
    {
        // Act
        var axis = HistoryChartAxis.GetLineValueAxis(12, 18, 300, isPercent: false, isArea: true, axisMinimum: 15, axisMaximum: 40);

        // Assert
        Assert.Equal((0, 40), GetBounds(0, 18, axis));
        Assert.Null(axis.SuggestedMinimum);
    }

    [Fact]
    public void WhenLinesRequestARangeAboveZero_ThenTheAxisStartsNearTheRange()
    {
        // Act
        var axis = HistoryChartAxis.GetLineValueAxis(32, 38, 300, isPercent: false, isArea: false, axisMinimum: 30, axisMaximum: 40);

        // Assert
        Assert.Equal((30, 40), GetBounds(32, 38, axis));
    }

    [Fact]
    public void WhenTheRangeIsBeyondTheLargestStep_ThenTheStepIsTheLargestWholeStep()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(0, 1e15, 300);

        // Assert
        Assert.Equal(1_000_000_000, axis.Step);
    }

    [Theory]
    [InlineData(double.NaN, 1)]
    [InlineData(0, double.PositiveInfinity)]
    public void WhenAValueIsNotFinite_ThenTheStepIsOne(double minimum, double maximum)
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(minimum, maximum, 300);

        // Assert
        Assert.Equal(new HistoryChartValueAxis(1, false, null, null), axis);
    }

    [Fact]
    public void WhenMinimumIsAboveMaximum_ThenTheyAreSwapped()
    {
        // Act
        var axis = HistoryChartAxis.GetValueAxis(1200, 0, 300);

        // Assert
        Assert.Equal(500, axis.Step);
    }

    [Theory]
    [InlineData(1352, 9)]
    [InlineData(600, 6)]
    [InlineData(368, 4)]
    [InlineData(100, 2)]
    [InlineData(double.NaN, 2)]
    public void WhenLinesHaveAWidth_ThenAboutOneTimeLabelFitsPer90Pixels(double width, int expected)
    {
        // Act
        var count = HistoryChartAxis.GetTimeLabelCount(width);

        // Assert
        Assert.Equal(expected, count);
    }

    [Theory]
    [InlineData(1352, 3)]
    [InlineData(600, 6)]
    [InlineData(368, 12)]
    [InlineData(100, 12)]
    public void WhenADayIsSplitByTheWidth_ThenTheSpacingIsARoundStepThatFitsIt(double width, int expectedHours)
    {
        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.FromHours(24), null, width);

        // Assert
        Assert.Equal(TimeSpan.FromHours(expectedHours), spacing);
    }

    [Fact]
    public void WhenRangesAndWidthsVary_ThenEverySpacingIsARoundStepThatSplitsTheRangeIntoAFewParts()
    {
        // Arrange
        double[] widths = [100, 368, 600, 1128, 1352];

        // Act & Assert
        for (var range = TimeSpan.FromSeconds(30); range <= TimeSpan.FromDays(730); range *= 1.3)
        {
            foreach (var width in widths)
            {
                var spacing = HistoryChartAxis.GetTimeLabelSpacing(range, null, width);
                var parts = range / spacing;
                Assert.Contains(spacing, HistoryChartAxis.TimeLabelSteps);
                Assert.True(parts <= Math.Max(HistoryChartAxis.GetTimeLabelCount(width) - 1, 5), $"{range} at {width} px is split every {spacing}");
                Assert.True(parts >= 2 || range < TimeSpan.FromSeconds(2), $"{range} at {width} px is split every {spacing}");
            }
        }
    }

    [Theory]
    [InlineData(7, 3)]
    [InlineData(30, 14)]
    public void WhenTheNextRoundStepLeavesOneLabel_ThenTheLargestStepThatSplitsTheRangeInTwoIsTaken(int rangeDays, int expectedDays)
    {
        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.FromDays(rangeDays), null, 352);

        // Assert
        Assert.Equal(TimeSpan.FromDays(expectedDays), spacing);
    }

    [Theory]
    [InlineData(120, 30, 30)]
    [InlineData(1440, 240, 240)]
    public void WhenTheBucketIsLongerThanTheSpacing_ThenTheSpacingIsTheBucket(int rangeMinutes, int bucketMinutes, int expectedMinutes)
    {
        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(
            TimeSpan.FromMinutes(rangeMinutes), TimeSpan.FromMinutes(bucketMinutes), 1352);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), spacing);
    }

    [Theory]
    [InlineData(60, 30)]
    [InlineData(60, 720)]
    public void WhenTheBucketIsAtLeastHalfTheRange_ThenTheSpacingIgnoresIt(int rangeMinutes, int bucketMinutes)
    {
        // Arrange
        var range = TimeSpan.FromMinutes(rangeMinutes);

        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(range, TimeSpan.FromMinutes(bucketMinutes), 1352);

        // Assert
        Assert.Equal(HistoryChartAxis.GetTimeLabelSpacing(range, null, 1352), spacing);
        Assert.True(range / spacing >= 2, $"{range} is split every {spacing}");
    }

    [Theory]
    [InlineData(1, 24 * 60, 20 * 60)] // the bucket of the day started at midnight
    [InlineData(5, 60, 60)]
    [InlineData(24 * 60, 60, 24 * 60)]
    [InlineData(60, null, 60)]
    public void WhenTheDrawnRangeIsRead_ThenItStartsWithTheBucketOnlyWhenThatIsLongerThanTheRange(
        int rangeMinutes, int? bucketMinutes, int expectedMinutes)
    {
        // Arrange
        var to = new DateTimeOffset(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
        HistoryBucket? bucket = bucketMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

        // Act
        var range = HistoryChartAxis.GetDrawnRange(to.AddMinutes(-rangeMinutes), to, bucket);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), range);
    }

    [Fact]
    public void WhenTheRangeIsEmpty_ThenTheSpacingIsTheShortestStep()
    {
        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.Zero, null, 1352);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1), spacing);
    }

    [Fact]
    public void WhenLabelsShowAWeekOrAMonth_ThenTheSpacingIsWholeDays()
    {
        // Act
        var week = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.FromDays(7), null, 1352);
        var month = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.FromDays(30), null, 1352);

        // Assert
        Assert.Equal(TimeSpan.FromDays(1), week);
        Assert.Equal(TimeSpan.FromDays(7), month);
    }

    [Theory]
    [InlineData(365, 400, 182)]
    [InlineData(365, 1352, 60)]
    [InlineData(730, 100, 365)]
    public void WhenTheRangeIsAYearOrLonger_ThenTheSpacingIsMonthsLong(int rangeDays, double width, int expectedDays)
    {
        // Act
        var spacing = HistoryChartAxis.GetTimeLabelSpacing(TimeSpan.FromDays(rangeDays), null, width);

        // Assert
        Assert.Equal(TimeSpan.FromDays(expectedDays), spacing);
    }

    [Theory]
    [InlineData(10, 0.5, "HH:mm:ss")]
    [InlineData(60, 10, "HH:mm")]
    [InlineData(1439, 180, "HH:mm")]
    [InlineData(1440, 180, "ddd HH:mm")]
    [InlineData(4320, 720, "ddd HH:mm")]
    [InlineData(10080, 1440, "MM-dd")]
    [InlineData(86400, 43200, "MM-dd")]
    [InlineData(525600, 86400, "yyyy-MM")]
    public void WhenRangeAndSpacingHaveALength_ThenTheTimeLabelsTellEveryLabelApart(int rangeMinutes, double spacingMinutes, string expected)
    {
        // Act
        var format = HistoryChartAxis.GetTimeLabelFormat(TimeSpan.FromMinutes(rangeMinutes), TimeSpan.FromMinutes(spacingMinutes));

        // Assert
        Assert.Equal(expected, format);
    }

    [Fact]
    public void WhenStacksHaveOnlyPositiveValues_ThenTheRangeReachesTheHighestSumFromZero()
    {
        // Arrange
        double[][] seriesValues = [[1, 2, 0], [3, 0, 5]];

        // Act
        var (minimum, maximum) = HistoryChartAxis.GetStackRange(seriesValues);

        // Assert
        Assert.Equal(0, minimum);
        Assert.Equal(5, maximum);
    }

    [Fact]
    public void WhenStacksHavePositiveAndNegativeValues_ThenTheRangeSpansBothSums()
    {
        // Arrange
        double[][] seriesValues = [[4, 1], [-2, -3], [1, -1]];

        // Act
        var (minimum, maximum) = HistoryChartAxis.GetStackRange(seriesValues);

        // Assert
        Assert.Equal(-4, minimum);
        Assert.Equal(5, maximum);
    }

    [Fact]
    public void WhenSeriesDoNotHaveOneValuePerBucket_ThenItIsAnArgumentError()
    {
        // Arrange
        double[][] seriesValues = [[1, 2], [3]];

        // Act & Assert
        Assert.Throws<ArgumentException>(() => HistoryChartAxis.GetStackRange(seriesValues));
    }

    [Fact]
    public void WhenBarsInWattHoursHaveNoRequestedRange_ThenTheyKeepTheirUnitAndTwoDecimals()
    {
        // Act
        var (factor, format) = HistoryChartAxis.GetBarUnit(StateUnit.WattHour, 0, 4, null, null);

        // Assert
        Assert.Equal(1, factor);
        Assert.Equal("3.5 Wh", (3.5 * factor).ToString(format, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void WhenTheLargestBarIsInKilowattHours_ThenTheBarsAreLabeledInKilowattHours()
    {
        // Act
        var (factor, format) = HistoryChartAxis.GetBarUnit(StateUnit.WattHour, 0, 1500, null, null);

        // Assert
        Assert.Equal(0.001, factor);
        Assert.Equal("1.5 kWh", (1500 * factor).ToString(format, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(null, 20000.0)]
    [InlineData(-20000.0, null)]
    public void WhenTheRequestedRangeReachesKilowattHours_ThenBarsOfAFewWattHoursAreLabeledInKilowattHoursWithoutReadingZero(
        double? axisMinimum, double? axisMaximum)
    {
        // Act
        var (factor, format) = HistoryChartAxis.GetBarUnit(StateUnit.WattHour, 0, 4, axisMinimum, axisMaximum);

        // Assert - a bar keeps three significant digits, and a label of the axis is as short as its value.
        Assert.Equal(0.001, factor);
        Assert.Equal("0.0035 kWh", (3.5 * factor).ToString(format, CultureInfo.InvariantCulture));
        Assert.Equal("0.00234 kWh", (2.34 * factor).ToString(format, CultureInfo.InvariantCulture));
        Assert.Equal("5 kWh", (5000 * factor).ToString(format, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void WhenBarsHaveNoUnitAndAreBelowOne_ThenTheyKeepThreeSignificantDigits()
    {
        // Act
        var (factor, format) = HistoryChartAxis.GetBarUnit(StateUnit.Default, -0.004, 0, null, null);

        // Assert
        Assert.Equal(1, factor);
        Assert.Equal("-0.00412", (-0.00412).ToString(format, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(double.NaN, double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity, null)]
    public void WhenARequestedEndOfBarsIsNotFinite_ThenItCountsAsNone(double? axisMinimum, double? axisMaximum)
    {
        // Act
        var unit = HistoryChartAxis.GetBarUnit(StateUnit.WattHour, 0, 4, axisMinimum, axisMaximum);

        // Assert
        Assert.Equal(HistoryChartAxis.GetBarUnit(StateUnit.WattHour, 0, 4, null, null), unit);
    }
}
