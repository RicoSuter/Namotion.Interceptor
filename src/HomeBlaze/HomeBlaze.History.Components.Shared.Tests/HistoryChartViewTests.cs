using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.History.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Interop;
using MudBlazor.Services;

namespace HomeBlaze.History.Components.Shared.Tests;

public class HistoryChartViewTests : IAsyncLifetime
{
    private static readonly DateTimeOffset From = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = From.AddHours(2);

    private readonly BunitContext _context = new();

    public Task InitializeAsync()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddScoped<ITimeZoneDisplay, TimeZoneDisplayService>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Fact]
    public void WhenBandsShareAState_ThenItHasOneColorAndEachLegendNamesOnlyItsOwnStates()
    {
        // Arrange
        var data = new HistoryChartData(From, To)
        {
            Bands =
            [
                new HistoryChartBand("First", [new(From, From.AddHours(1), "Running"), new(From.AddHours(1), To, "Stopped")]),
                new HistoryChartBand("Second", [new(From, From.AddHours(1), null) { IsUnknown = true }, new(From.AddHours(1), To, "Stopped")])
            ]
        };

        // Act
        var view = Render(data);

        // Assert
        var bands = view.FindAll("[data-testid=history-chart-band]");
        Assert.Contains("#00B8A9 0%, #00B8A9 50%, #F6A609 50%", bands[0].GetAttribute("style"));
        Assert.Contains("transparent 0%, transparent 50%, #F6A609 50%", bands[1].GetAttribute("style"));
        Assert.Equal(
            ["Running, Stopped", "Stopped, No data"],
            view.FindAll("[data-testid=history-chart-band-legend]").Select(legend => legend.GetAttribute("title")));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(90)]
    public void WhenABarIsNotAtTheStartOfABucket_ThenTheErrorNamesItsLine(int minutes)
    {
        // Arrange
        var data = CreateBars(new HistoryPoint(From.AddMinutes(minutes), 1.5, null));

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Render(data));
        Assert.Contains("'Import' is at", exception.Message);
        Assert.Contains("start of a bucket", exception.Message);
    }

    [Fact]
    public void WhenABarHasNoFiniteNumber_ThenItsBucketIsEmptyAndTheOthersKeepTheirPlace()
    {
        // Arrange
        ReportSize();
        var data = CreateBars(new HistoryPoint(From, double.NaN, null), new HistoryPoint(From.AddHours(1), 2.5, null));

        // Act
        var view = Render(data);

        // Assert
        var series = Assert.Single(view.FindComponent<HistoryChartPlot>().Instance.ChartSeries!);
        Assert.Equal([0, 2.5], series.Data.Values);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenNoPointHasAFiniteNumber_ThenTheChartSaysThatThereIsNoData(bool isBars)
    {
        // Arrange
        var data = CreateBars(new HistoryPoint(From, double.NaN, null), new HistoryPoint(From.AddHours(1), null, null)) with { IsBars = isBars };

        // Act
        var view = Render(data);

        // Assert
        Assert.Single(view.FindAll("[data-testid=history-chart-empty]"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void WhenAPointHasNoFiniteNumber_ThenTheLineIsInterruptedThere(double? number)
    {
        // Arrange
        ReportSize();
        HistoryPoint[] points =
        [
            new(From, 1, null),
            new(From.AddMinutes(10), 2, null),
            new(From.AddMinutes(20), number, null),
            new(From.AddMinutes(30), 3, null),
            new(From.AddMinutes(40), 4, null)
        ];
        var data = new HistoryChartData(From, To) { Lines = [new HistoryChartLine("Import", "#2979FF", points)] };

        // Act
        var view = Render(data);

        // Assert: the first series is the invisible one that holds the time axis to the window
        var chart = view.FindComponent<HistoryChartPlot>();
        Assert.Equal(["Import", "Import"], chart.Instance.ChartSeries!.Skip(1).Select(series => series.Name));
    }

    // The view draws the plot once the browser has reported a size.
    private void ReportSize() => _context.JSInterop
        .Setup<BoundingClientRect[]>("mudResizeObserver.connect", _ => true)
        .SetResult([new BoundingClientRect { Width = 600, Height = 200 }]);

    private static HistoryChartData CreateBars(params HistoryPoint[] points) => new(From, To)
    {
        Bucket = TimeSpan.FromHours(1),
        Lines = [new HistoryChartLine("Import", "#2979FF", points)],
        IsBars = true
    };

    private IRenderedComponent<HistoryChartView> Render(HistoryChartData data) =>
        _context.Render<HistoryChartView>(parameters => parameters.Add(chart => chart.Data, data));
}
