using HomeBlaze.History.Components.Shared;
using MudBlazor;
using Xunit;

namespace HomeBlaze.History.Components.Shared.Tests;

public class HistoryChartPlotTests
{
    [Fact]
    public void WhenOptionsAreStackedBarOptions_ThenTheChartTypeIsStackedBar()
    {
        // Arrange
        var stackedBarOptions = new StackedBarChartOptions();
        var barOptions = new BarChartOptions();
        var timeSeriesOptions = new TimeSeriesChartOptions();

        // Act
        var stackedBarType = HistoryChartPlot.GetChartType(stackedBarOptions);
        var barType = HistoryChartPlot.GetChartType(barOptions);
        var timeSeriesType = HistoryChartPlot.GetChartType(timeSeriesOptions);

        // Assert
        Assert.Equal(ChartType.StackedBar, stackedBarType);
        Assert.Equal(ChartType.Bar, barType);
        Assert.Equal(ChartType.Timeseries, timeSeriesType);
    }
}
