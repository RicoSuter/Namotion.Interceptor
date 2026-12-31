using System.Text.RegularExpressions;
using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History.Components.Tests;

public sealed partial class HistoryChartWidgetAccessTests : WidgetAccessTestBase
{
    private const string MissingPath = "/Nothing";
    private const string TemperaturePath = "/" + nameof(ChartAccessRoot.Temperature);
    private const string PressurePath = "/" + nameof(ChartAccessRoot.Pressure);

    private readonly ChartAccessRoot _root;

    public HistoryChartWidgetAccessTests()
    {
        var context = SubjectContextFactory.Create(new ServiceCollection());
        _root = new ChartAccessRoot(context) { Temperature = 21, Pressure = 2 };
        var resolver = new SubjectPathResolver(context, () => _root);

        Services.AddSingleton(context);
        Services.AddSingleton(resolver);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(TimeProvider.System);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenASeriesIsBoundToAPropertyTheUserMayNotRead_ThenTheChartRendersAsForAPathThatLeadsNowhere(bool refusesHistoryOnly)
    {
        // Arrange
        var temperature = GetProperty(nameof(ChartAccessRoot.Temperature));
        (refusesHistoryOnly ? Permissions.CannotReadHistory : Permissions.CannotRead).Add(temperature);

        // Act
        var hidden = Normalize(RenderChartWithoutStore(TemperaturePath), TemperaturePath);
        var missing = Normalize(RenderChartWithoutStore(MissingPath), MissingPath);

        // Assert
        Assert.Equal(missing, hidden);
    }

    [Fact]
    public void WhenASeriesIsBoundToAPropertyTheUserMayRead_ThenTheChartRendersOtherwiseThanForAPathThatLeadsNowhere()
    {
        // Act
        var readable = Normalize(RenderChartWithoutStore(TemperaturePath), TemperaturePath);
        var missing = Normalize(RenderChartWithoutStore(MissingPath), MissingPath);

        // Assert
        Assert.NotEqual(missing, readable);
        Assert.Contains("Water temperature", readable);
    }

    [Fact]
    public void WhenTheUserLosesReadAccess_ThenTheShownDataIsDroppedAtOnceAndTheSeriesIsMissing()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;
        var history = new TestHistoryStore(new HistoryCoverage(now.AddDays(-2), now.AddDays(1)))
            .Add(TemperaturePath, now.AddHours(-2), 20)
            .Add(TemperaturePath, now.AddHours(-1), 22)
            .Add(PressurePath, now.AddHours(-2), 1)
            .Add(PressurePath, now.AddHours(-1), 3);
        var store = new ChartStoreSubject(history);
        _root.Store = store;
        var chart = RenderChart(TemperaturePath, PressurePath);
        chart.WaitForAssertion(() => Assert.Null(chart.Find("[data-testid=history-chart-view]").GetAttribute("aria-busy")));

        // Act
        store.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Permissions.CannotRead.Add(GetProperty(nameof(ChartAccessRoot.Temperature)));
        Permissions.RaiseChanged();

        // Assert
        try
        {
            // The query for the new access waits at the gate, so the view can only show the placeholder.
            chart.WaitForAssertion(() =>
            {
                Assert.Equal("true", chart.Find("[data-testid=history-chart-view]").GetAttribute("aria-busy"));
                Assert.DoesNotContain("Water temperature", chart.Markup);
                Assert.Contains("Pressure", chart.Markup);
            });
        }
        finally
        {
            store.Gate.SetResult();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheLegendShowsTheNewestBucketOfASeries_ThenItShowsOnlyForAPropertyWhoseHistoryTheUserMayRead(bool? refusesHistoryOnly)
    {
        // Arrange
        var hour = BucketAlignment.BucketStart(DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        var history = new TestHistoryStore(new HistoryCoverage(hour.AddDays(-2), hour.AddDays(1)));

        // The next hour holds the value too, so the newest bucket holds it also when the hour turns while the test runs.
        foreach (var start in new[] { hour.AddHours(-1), hour, hour.AddHours(1) })
        {
            history.Add(TemperaturePath, start, 47.5).Add(PressurePath, start, 3.25);
        }

        _root.Store = new ChartStoreSubject(history);
        if (refusesHistoryOnly is { } historyOnly)
        {
            var temperature = GetProperty(nameof(ChartAccessRoot.Temperature));
            (historyOnly ? Permissions.CannotReadHistory : Permissions.CannotRead).Add(temperature);
        }

        // Act
        var chart = RenderChartWithAggregation(HistoryAggregations.Maximum, TemperaturePath, PressurePath);

        // Assert
        chart.WaitForAssertion(() =>
        {
            var values = chart.FindAll("[data-testid=history-chart-legend-value]").Select(value => value.TextContent).ToArray();
            Assert.Contains("3.25", values);
            Assert.Equal(refusesHistoryOnly is null, values.Contains("47.5"));
            Assert.Equal(refusesHistoryOnly is null, chart.Markup.Contains("Water temperature", StringComparison.Ordinal));
        });
    }

    private IRenderedComponent<HistoryChartWidget> RenderChart(params string[] paths) => RenderChartWithAggregation(null, paths);

    // The legend shows values, so the comparison with a path that leads nowhere also covers them.
    private IRenderedComponent<HistoryChartWidget> RenderChartWithAggregation(string? aggregation, params string[] paths)
    {
        var series = new HistoryChartSeries[paths.Length];
        for (var index = 0; index < paths.Length; index++)
        {
            series[index] = new HistoryChartSeries { Path = paths[index] };
        }

        var chart = new HistoryChart { Series = series, ShowLegendValues = true };
        if (aggregation is not null)
        {
            chart.Bucket = "1h";
            chart.Aggregation = aggregation;
        }

        _root.Chart = chart;
        return Render<HistoryChartWidget>(parameters => parameters.Add(widget => widget.Subject, chart));
    }

    // Waits for the first query, which finds no store and replaces the placeholder with the legend of every series.
    private string RenderChartWithoutStore(string path)
    {
        var chart = RenderChart(path);

        // Until the widget knows that there is no store, it renders the view with the legend inside it.
        chart.WaitForAssertion(() =>
        {
            Assert.Empty(chart.FindAll("[data-testid=history-chart-view]"));
            Assert.NotEmpty(chart.FindAll("[data-testid=history-chart-legend]"));
        });
        return chart.Markup;
    }

    private RegisteredSubjectProperty GetProperty(string name) => _root.TryGetRegisteredSubject()!.TryGetProperty(name)!;

    // The path shows where a series is missing, and the identifiers the renderer generates differ from render to render.
    // Like the normalization of WidgetReadAccessTests in HomeBlaze.Components.Tests, which this project does not reference.
    private static string Normalize(string markup, string path) =>
        GeneratedIdentifier().Replace(markup.Replace(path, "{path}", StringComparison.Ordinal), "$1=\"\"");

    [GeneratedRegex("(?<=\\s)(id|blazor:[A-Za-z]+)=\"[^\"]*\"")]
    private static partial Regex GeneratedIdentifier();
}
