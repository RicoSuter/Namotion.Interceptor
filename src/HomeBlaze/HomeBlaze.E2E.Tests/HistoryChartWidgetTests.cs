using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.E2E.Tests.Models;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Abstractions.Querying;
using HomeBlaze.History.Blazor;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests for the history chart widget on a markdown page.
/// </summary>
/// <remarks>
/// The query, the bands, the units and the refresh window are covered by the unit tests of
/// HomeBlaze.History.Blazor. What only a browser shows is that the block finds its widget, that the
/// widget reaches the history store of the host after its first interactive render, and how it lays out
/// what it got.
/// </remarks>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class HistoryChartWidgetTests
{
    private const int Timeout = 30000;
    private const string PageName = "HistoryChart.md";
    private const string MotorName = "chartmotor";
    private const string ValuesPageName = "HistoryChartValues.md";
    private const string ValuesSubjectName = "HistoryValues";
    private const string BarsPageName = "HistoryChartBars.md";
    private const string BarMotorName = "barmotor";
    private const string BarsLabel = "Daily energy";
    private const int DefaultHeight = 300;
    private const int PhoneWidth = 400;
    private const int DesktopWidth = 1400;
    private const string MissingText = "–";

    private static readonly Regex EnergyText = new(@"^\d[\d.]* k?Wh$");

    private static readonly TimeSpan RecordingTimeout = TimeSpan.FromSeconds(20);

    // The whole of the test of the many charts, from recording the values to the last chart.
    private static readonly TimeSpan ValuesTestBudget = TimeSpan.FromSeconds(120);

    private readonly PlaywrightFixture _fixture;

    public HistoryChartWidgetTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    // The chart queries once after its first render and then only after its refresh window of a minute, so the
    // page is opened only when the store of the host holds a recorded speed of the motor at the path the chart queries.
    private async Task<IPage> OpenPageAsync(int width)
    {
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[PageName]).Children[MotorName];
        await WaitUntilRecordedAsync(motor.TryGetRegisteredProperty(nameof(Motor.CurrentSpeed))!, point => point.Number is not null);
        return await OpenAsync(PageName, width);
    }

    private async Task<IPage> OpenAsync(string pageName, int width)
    {
        var page = await _fixture.CreatePageAsync();
        await page.SetViewportSizeAsync(width, 900);
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{pageName}");

        // The tabs and the charts are prerendered: a click before the circuit renders the page is lost, and its first render
        // replaces the elements that a test measures.
        await page.WaitUntilInteractiveAsync(Timeout);
        return page;
    }

    private async Task WaitUntilRecordedAsync(RegisteredSubjectProperty property, Func<HistoryPoint, bool> isRecorded, DateTime? deadline = null)
    {
        var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
        var path = property.GetHistoryPath(resolver) ?? throw new InvalidOperationException("The subject is not in the graph");
        var registry = _fixture.ServerServices.GetRequiredService<IInterceptorSubjectContext>().GetService<ISubjectRegistry>();

        // The condition is synchronous, so a poll starts a lookup and a later poll reads its result.
        Task<HistoryPoint?>? lookup = null;
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                if (lookup is { IsCompletedSuccessfully: true, Result: { } point } && isRecorded(point))
                {
                    return true;
                }

                if (lookup is null || lookup.IsCompleted)
                {
                    lookup = registry.KnownSubjects.Keys.OfType<IHistoryStore>().GetValueAtAsync(path, DateTimeOffset.UtcNow, CancellationToken.None);
                }

                return false;
            },
            deadline is { } end ? TimeSpan.FromMilliseconds(GetRemainingMilliseconds(end)) : RecordingTimeout,
            message: $"The history store did not record the expected value of {path}");
    }

    private static ILocator GetChart(IPage page, string legendLabel) =>
        page.GetByTestId("history-chart").Filter(new()
        {
            Has = page.GetByTestId("history-chart-legend-entry").GetByText(legendLabel, new() { Exact = true })
        });

    // The legend is null for a chart that shows no lines.
    private sealed record ChartLayout(
        Box Widget,
        Box Lines,
        Box Chart,
        Box? Legend,
        string[] ValueLabels,
        string[] TimeLabels,
        double LineTop,
        double LineBottom);

    private static Task<ChartLayout> GetLayoutAsync(IPage page, string legendLabel)
        => GetLayoutAsync(page, legendLabel, DateTime.UtcNow.AddMilliseconds(Timeout));

    // Waits until the chart is drawn at the size of its box with the axes spaced for that size, and reads it in the same
    // poll, so that what is asserted is the chart that was found ready. MudChart draws at a default size first and fits
    // itself to the box once it has measured it, and the view spaces the axes once it has measured the lines. The chart is
    // found by its legend in every poll, because a render can replace its elements. The first svg stands for the chart,
    // because MudChart renders more than one.
    private static async Task<ChartLayout> GetLayoutAsync(IPage page, string legendLabel, DateTime deadline)
    {
        JsonElement snapshot;
        try
        {
            // The label counts follow the rule of HistoryChartAxis and are computed from the live box, so a box that
            // changes while the chart settles, for example when a scrollbar appears, is waited for rather than measured.
            var handle = await page.WaitForFunctionAsync(
                LayoutScript,
                CreateLayoutArguments(legendLabel, isDiagnosis: false),
                new() { Timeout = GetRemainingMilliseconds(deadline) });
            snapshot = await handle.JsonValueAsync<JsonElement>();
        }
        catch (TimeoutException exception)
        {
            // The same script names the condition that is not met.
            var state = await page.EvaluateAsync<JsonElement>(LayoutScript, CreateLayoutArguments(legendLabel, isDiagnosis: true));
            throw new TimeoutException($"The chart '{legendLabel}' was not drawn at the size of its box in time: {state}", exception);
        }

        return new ChartLayout(
            ReadBox(snapshot.GetProperty("widget")),
            ReadBox(snapshot.GetProperty("lines")),
            ReadBox(snapshot.GetProperty("chart")),
            snapshot.GetProperty("legend").ValueKind == JsonValueKind.Null ? null : ReadBox(snapshot.GetProperty("legend")),
            snapshot.GetProperty("values").EnumerateArray().Select(text => text.GetString()!).ToArray(),
            snapshot.GetProperty("times").EnumerateArray().Select(text => text.GetString()!).ToArray(),
            snapshot.GetProperty("top").GetDouble(),
            snapshot.GetProperty("bottom").GetDouble());
    }

    private const string LayoutScript =
        """
        ([label, valueLabelPixels, timeLabelPixels, maximumTimeLabels, isDiagnosis]) => {
            const widget = [...document.querySelectorAll("[data-testid=history-chart]")].find(candidate =>
                [...candidate.querySelectorAll("[data-testid=history-chart-legend-entry] *")]
                    .some(element => element.childElementCount === 0 && element.textContent.trim() === label));
            const lines = widget?.querySelector("[data-testid=history-chart-lines]");
            const chart = lines?.querySelector("svg");
            if (!chart) return isDiagnosis ? (widget ? "no svg in the lines" : "no chart with that legend") : null;

            const box = lines.getBoundingClientRect();
            const valueLabels = box.height >= 2 * valueLabelPixels ? Math.floor(box.height / valueLabelPixels) : 2;
            const timeLabels = Math.floor(Math.min(Math.max(box.width / timeLabelPixels, 2), maximumTimeLabels));
            const paths = [...chart.querySelectorAll(".mud-charts-timeseries-series path")];
            const valueTexts = [...chart.querySelectorAll(".mud-charts-yaxis text")];

            // MudChart draws its value labels left of the chart until it has measured them and made room for them. Once
            // it has, the box of a label can still start a fraction of a pixel left of the chart, by the side bearing of
            // its first glyph, which depends on the value.
            if (box.width === 0 || box.height === 0 ||
                lines.getAttribute("data-axes-labels") !== `${valueLabels}x${timeLabels}` ||
                chart.getAttribute("viewBox") !== `0 0 ${Math.round(box.width)} ${Math.round(box.height)}` ||
                paths.length === 0 ||
                !valueTexts.every(text => text.getBBox().x >= -1)) {
                return isDiagnosis
                    ? `box ${box.width}x${box.height}, axes ${lines.getAttribute("data-axes-labels")} for ${valueLabels}x${timeLabels}, ` +
                      `viewBox ${chart.getAttribute("viewBox")}, ${paths.length} paths, value label x ${valueTexts.map(text => text.getBBox().x)}`
                    : null;
            }

            const rect = element => {
                const bounds = element.getBoundingClientRect();
                return { x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height };
            };
            const pathBoxes = paths.map(path => path.getBBox());
            const legend = widget.querySelector("[data-testid=history-chart-legend]");
            return {
                widget: rect(widget),
                lines: rect(lines),
                chart: rect(chart),
                legend: legend ? rect(legend) : null,
                values: valueTexts.map(text => text.textContent),
                times: [...chart.querySelectorAll(".mud-charts-xaxis text")].map(text => text.textContent),
                top: Math.min(...pathBoxes.map(path => path.y)),
                bottom: Math.max(...pathBoxes.map(path => path.y + path.height))
            };
        }
    """;

    private static object[] CreateLayoutArguments(string legendLabel, bool isDiagnosis) =>
    [
        legendLabel,
        HistoryChartAxis.PixelsPerValueLabel,
        HistoryChartAxis.PixelsPerTimeLabel,
        HistoryChartAxis.MaximumTimeLabelCount,
        isDiagnosis
    ];

    private static Box ReadBox(JsonElement box) => new(
        box.GetProperty("x").GetDouble(),
        box.GetProperty("y").GetDouble(),
        box.GetProperty("width").GetDouble(),
        box.GetProperty("height").GetDouble());

    // Playwright reads a timeout of zero as no timeout.
    private static float GetRemainingMilliseconds(DateTime deadline)
        => (float)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);

    [Fact]
    public async Task WhenAPageHasAHistoryChart_ThenItDrawsTheLineTheBandAndTheCurrentValues()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var chart = GetChart(page, "Chart speed");

        // Assert
        // MudChart renders more than one svg, so the first stands for the chart.
        await Assertions.Expect(chart.GetByTestId("history-chart-lines").Locator("svg").First)
            .ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByTestId("history-chart-band"))
            .ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-entry"))
            .ToHaveCountAsync(2, new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-value").First)
            .Not.ToHaveTextAsync(MissingText, new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-note")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(chart.GetByTestId("history-chart-query-error")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAChartMixesUnits_ThenItShowsAnErrorThatNamesTheSeries()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var error = page.GetByTestId("widget-argument-error").Filter(new() { HasText = "Mixed temperature" });

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(error).ToContainTextAsync("has another unit than 'Mixed speed'");
    }

    [Fact]
    public async Task WhenAChartHasAnUnknownAggregation_ThenItShowsAnErrorThatNamesTheAggregation()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var error = page.GetByTestId("widget-argument-error").Filter(new() { HasText = "Median" });

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(error).ToHaveTextAsync(
            "Unknown aggregation 'Median': use one of TimeWeightedAverage, Average, SampleAverage, Minimum, Maximum, Sum, StandardDeviation, Last, First, Count, Delta, Integral");
    }

    [Fact]
    public async Task WhenABucketIsTooSmallForTheRange_ThenItShowsAnErrorThatNamesTheSmallestBucketThatFits()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var error = page.GetByTestId("widget-argument-error").Filter(new() { HasText = "Bucket '1s'" });

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(error).ToHaveTextAsync("Bucket '1s' is too small for range '1h': use 10s or more, or Auto");
    }

    [Fact]
    public async Task WhenScreenIsWide_ThenTheLinesFillTheWidthAtTheirHeightWithAFewValueLabels()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var layout = await GetLayoutAsync(page, "Chart speed");

        // Assert
        Assert.InRange(layout.Lines.Width, layout.Widget.Width - 2, layout.Widget.Width + 2);
        Assert.InRange(layout.Lines.Height, DefaultHeight - 1, DefaultHeight + 1);
        Assert.InRange(layout.Chart.Width, layout.Lines.Width - 1, layout.Lines.Width + 1);
        Assert.InRange(layout.Chart.Height, layout.Lines.Height - 1, layout.Lines.Height + 1);
        Assert.InRange(layout.ValueLabels.Length, 3, 7);
    }

    [Fact]
    public async Task WhenScreenIsAsNarrowAsAPhone_ThenTheLinesFillTheWidthAndGetLowerWithFewerValueLabels()
    {
        // Arrange & Act
        var page = await OpenPageAsync(PhoneWidth);
        var layout = await GetLayoutAsync(page, "Chart speed");

        // Assert
        Assert.InRange(layout.Lines.Width, layout.Widget.Width - 2, layout.Widget.Width + 2);
        Assert.True(layout.Lines.Height < DefaultHeight - 50, $"The lines are {layout.Lines.Height} px high on a phone");
        Assert.InRange(layout.Lines.Height, layout.Lines.Width / 2 - 2, layout.Lines.Width / 2 + 2);
        Assert.InRange(layout.Chart.Height, layout.Lines.Height - 1, layout.Lines.Height + 1);
        Assert.InRange(layout.ValueLabels.Length, 2, 4);
    }

    // Records in every frame from the parsed prerendered page on the height of the chart with the legend entry, whether it
    // is drawn with its data, and where its visible chart, plot, value labels and band are, so the chart before and after
    // the data arrived can be compared.
    private const string FrameRecorderScript =
        """
        label => {
            window.historyChartFrames = [];
            const isVisible = element => element != null && getComputedStyle(element).visibility === "visible";
            const record = () => {
                if (document.readyState !== "loading") {
                    const widget = [...document.querySelectorAll("[data-testid=history-chart]")].find(candidate =>
                        [...candidate.querySelectorAll("[data-testid=history-chart-legend-entry] *")]
                            .some(element => element.childElementCount === 0 && element.textContent.trim() === label));
                    if (widget) {
                        const origin = widget.getBoundingClientRect();
                        const height = Math.round(origin.height * 10) / 10;

                        // Lines are drawn once their chart is shown, and bands without lines once they and their range are.
                        const lines = widget.querySelector("[data-testid=history-chart-lines]");
                        const chart = lines?.querySelector("svg");
                        const band = widget.querySelector("[data-testid=history-chart-band]");
                        const isDrawn = lines
                            ? isVisible(chart) && chart.querySelector(".mud-charts-timeseries-series path, .mud-charts-bar-series path") != null
                            : band !== null && widget.querySelector("[data-testid=history-chart-range]") !== null;

                        // A horizontal grid line spans the plot area. A label left of the chart is one MudChart has not placed yet.
                        const left = element => element ? Math.round(element.getBoundingClientRect().left - origin.left) : "none";
                        const gridLine = isVisible(chart)
                            ? [...chart.querySelectorAll(".mud-charts-grid path")].find(path => path.getBoundingClientRect().height < 1)
                            : null;
                        const labelsOutside = isVisible(chart) && [...chart.querySelectorAll(".mud-charts-yaxis text")]
                            .some(text => text.textContent.trim() !== "" && text.getBoundingClientRect().left < chart.getBoundingClientRect().left - 1);
                        const layout = `chart ${isVisible(chart) ? left(chart) : "none"}, plot ${left(gridLine)}, ` +
                            `band ${isVisible(band) ? left(band) : "none"}${labelsOutside ? ", labels outside" : ""}`;

                        // Set by the script of the view once MudChart has placed the chart, rather than by the fallback of its style.
                        const isReady = widget.querySelector("[data-testid=history-chart-view]")?.hasAttribute("data-plot-ready") === true;
                        const legend = widget.querySelector("[data-testid=history-chart-legend]");
                        const legendEnd = legend ? Math.round(legend.getBoundingClientRect().right - origin.left) : -1;

                        const last = window.historyChartFrames.at(-1);
                        if (!last || last.height !== height || last.isDrawn !== isDrawn || last.layout !== layout || last.isReady !== isReady ||
                            last.legendEnd !== legendEnd) {
                            window.historyChartFrames.push({ height, isDrawn, layout, isReady, hasLines: lines !== null, legendEnd });
                        }
                    }
                }

                requestAnimationFrame(record);
            };
            requestAnimationFrame(record);
        }
        """;

    [Theory]
    [InlineData("Chart speed", DesktopWidth, PageName, MotorName)]
    [InlineData("Pair speed", PhoneWidth, PageName, MotorName)]
    [InlineData("Compact speed", PhoneWidth, PageName, MotorName)]
    [InlineData("Band status", PhoneWidth, PageName, MotorName)]
    [InlineData(BarsLabel, PhoneWidth, BarsPageName, BarMotorName)]
    public async Task WhenAPageWithAChartLoads_ThenNothingInItMovesWhileItsDataArrives(
        string legendLabel, int width, string pageName, string motorName)
    {
        // Arrange
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[pageName]).Children[motorName];
        await WaitUntilRecordedAsync(motor.TryGetRegisteredProperty(nameof(Motor.CurrentSpeed))!, point => point.Number is not null);
        var page = await _fixture.CreatePageAsync();
        await page.SetViewportSizeAsync(width, 900);
        await page.AddInitScriptAsync($"({FrameRecorderScript})({JsonSerializer.Serialize(legendLabel)})");

        // Act
        await page.GotoAsync($"{_fixture.ServerAddress}pages/Demo/{pageName}");
        await page.WaitForFunctionAsync("() => window.historyChartFrames?.at(-1)?.isDrawn === true", null, new() { Timeout = Timeout });

        // Assert
        var frames = (await page.EvaluateAsync<JsonElement>("() => window.historyChartFrames"))
            .EnumerateArray()
            .Select(frame => new RecordedFrame(
                frame.GetProperty("height").GetDouble(),
                frame.GetProperty("isDrawn").GetBoolean(),
                frame.GetProperty("layout").GetString()!,
                frame.GetProperty("isReady").GetBoolean(),
                frame.GetProperty("hasLines").GetBoolean(),
                frame.GetProperty("legendEnd").GetDouble()))
            .ToArray();
        var final = frames[^1];
        var description = string.Join(", ", frames.Select(frame =>
            $"{frame.Height} px ({(frame.IsDrawn ? "drawn" : "loading")}, {frame.Layout}, legend to {frame.LegendEnd})"));
        Assert.False(frames[0].IsDrawn, $"The first recorded frame already shows the drawn chart: {description}");
        Assert.All(frames, frame => Assert.True(Math.Abs(frame.Height - final.Height) <= 1, $"The chart was {description} high"));
        Assert.All(frames.Where(frame => frame.Layout != HiddenLayout), frame => Assert.Equal(final.Layout, frame.Layout));
        Assert.All(frames, frame => Assert.True(frame.LegendEnd == final.LegendEnd, $"The legend moved: {description}"));
        Assert.DoesNotContain("labels outside", final.Layout);
        Assert.True(!final.HasLines || final.IsReady, $"The chart was not marked ready by its script: {description}");
    }

    // The layout of a frame that shows neither the plot nor the band.
    private const string HiddenLayout = "chart none, plot none, band none";

    private sealed record RecordedFrame(double Height, bool IsDrawn, string Layout, bool IsReady, bool HasLines, double LegendEnd);

    [Theory]
    [InlineData(PhoneWidth)]
    [InlineData(DesktopWidth)]
    public async Task WhenAChartIsInATabThatIsHiddenAtFirst_ThenItIsDrawnInsideItsBoxWhenTheTabIsShown(int width)
    {
        // Arrange
        const int height = 200;
        var page = await OpenPageAsync(width);
        var chart = GetChart(page, "Tab speed");

        // A hidden tab is not rendered, so the chart is first drawn when its tab is shown.
        await Assertions.Expect(page.GetByTestId("tab-layout").GetByRole(AriaRole.Tab, new() { Name = "Speed" })).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(chart).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

        // Act
        await page.GetByTestId("tab-layout").GetByRole(AriaRole.Tab, new() { Name = "Speed" }).ClickAsync();
        var layout = await GetLayoutAsync(page, "Tab speed");

        // Assert
        var legend = layout.Legend ?? throw new InvalidOperationException("The chart has no legend");
        var expectedHeight = Math.Min(height, layout.Lines.Width / 2);
        Assert.InRange(layout.Lines.Height, expectedHeight - 2, expectedHeight + 2);
        Assert.InRange(layout.Chart.Height, layout.Lines.Height - 1, layout.Lines.Height + 1);
        Assert.InRange(layout.Chart.Bottom, layout.Lines.Top, layout.Lines.Bottom + 1);
        Assert.True(layout.Chart.Bottom <= legend.Top + 1,
            $"The chart ends at {layout.Chart.Bottom} px, below the top of the legend at {legend.Top} px");
    }

    [Theory]
    [InlineData(PhoneWidth)]
    [InlineData(DesktopWidth)]
    public async Task WhenAChartHasLinesAndABand_ThenTheLineLegendIsAboveTheBandAndTheBandSpansThePlotArea(int width)
    {
        // Arrange
        var page = await OpenPageAsync(width);
        var chart = GetChart(page, "Chart speed");
        await GetLayoutAsync(page, "Chart speed");
        var band = chart.GetByTestId("history-chart-band");
        await Assertions.Expect(band).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Act - MudChart widens the space left of the plot once it has measured its value labels, and the band follows
        // the plot area it drew, so the edges are read once they agree. The other boxes are read in the same poll,
        // because the values of the legend change every second and can move what follows them.
        var edges = await page.WaitForFunctionAsync(
            """
            ([widget, band]) => {
                const lines = widget.querySelector("[data-testid=history-chart-lines]");
                const legend = widget.querySelector("[data-testid=history-chart-legend]");
                const gridLine = [...lines.querySelectorAll(".mud-charts-grid path")]
                    .map(path => path.getBoundingClientRect())
                    .find(box => box.height < 1 && box.width > 0);
                const bandBox = band.getBoundingClientRect();
                if (!gridLine || Math.abs(bandBox.left - gridLine.left) > 2 || Math.abs(bandBox.right - gridLine.right) > 2) {
                    return null;
                }

                const rect = element => {
                    const bounds = element.getBoundingClientRect();
                    return { x: bounds.x, y: bounds.y, width: bounds.width, height: bounds.height };
                };
                const legendEntries = legend.querySelectorAll("[data-testid=history-chart-legend-entry]");
                return {
                    bandLeft: bandBox.left, plotLeft: gridLine.left, plotRight: gridLine.right,
                    lines: rect(lines),
                    legend: rect(legend),
                    lastLegendEntry: rect(legendEntries[legendEntries.length - 1]),
                    header: rect(widget.querySelector("[data-testid=history-chart-band-header]"))
                };
            }
            """,
            new object[] { await chart.ElementHandleAsync(), await band.ElementHandleAsync() },
            new() { Timeout = Timeout });
        var aligned = await edges.JsonValueAsync<JsonElement>();
        var lines = ReadBox(aligned.GetProperty("lines"));
        var legend = ReadBox(aligned.GetProperty("legend"));
        var lastLegendEntry = ReadBox(aligned.GetProperty("lastLegendEntry"));
        var header = ReadBox(aligned.GetProperty("header"));

        // Assert
        var plotLeft = aligned.GetProperty("plotLeft").GetDouble();
        Assert.True(plotLeft > lines.Left + 10, $"The plot starts at {plotLeft} px, at the left edge of the lines at {lines.Left} px");
        Assert.InRange(aligned.GetProperty("bandLeft").GetDouble(), plotLeft - 2, plotLeft + 2);
        var plotRight = aligned.GetProperty("plotRight").GetDouble();
        Assert.InRange(lastLegendEntry.Right, plotRight - 2, plotRight + 2);
        Assert.True(legend.Top >= lines.Bottom - 1,
            $"The legend starts at {legend.Top} px, above the bottom of the lines at {lines.Bottom} px");
        Assert.True(legend.Bottom <= header.Top + 1,
            $"The legend ends at {legend.Bottom} px, below the top of the band header at {header.Top} px");
        await Assertions.Expect(chart.GetByTestId("history-chart-band-header").GetByTestId("history-chart-legend-entry"))
            .ToContainTextAsync("Chart status");
        await Assertions.Expect(chart.GetByTestId("history-chart-legend").GetByText("Chart status")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(chart.GetByTestId("history-chart-range")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Theory]
    [InlineData(PhoneWidth)]
    [InlineData(DesktopWidth)]
    public async Task WhenAChartIsCompact_ThenItHasNoAxisLabelsAndItsPlotAndLegendSpanTheBox(int width)
    {
        // Arrange
        var page = await OpenPageAsync(width);
        var chart = GetChart(page, "Compact speed");
        var lines = chart.GetByTestId("history-chart-lines");
        await Assertions.Expect(lines.Locator("svg").First).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Act - the chart is drawn larger than its box, which clips the space MudChart keeps around the plot, so it is
        // read once its drawing has the size of its svg and has lines. The widest path is the one that holds the time
        // axis to the range, which spans the plot.
        var drawing = await page.WaitForFunctionAsync(
            """
            lines => {
                const chart = lines.querySelector("svg");
                const size = chart.getBoundingClientRect();
                const paths = [...chart.querySelectorAll(".mud-charts-timeseries-series path")].map(path => path.getBoundingClientRect());
                if (chart.getAttribute("viewBox") !== `0 0 ${Math.round(size.width)} ${Math.round(size.height)}` || paths.length === 0) {
                    return null;
                }

                const plot = paths.reduce((widest, path) => path.width > widest.width ? path : widest);
                const box = lines.getBoundingClientRect();
                const legendEntry = lines.closest("[data-testid=history-chart]").querySelector("[data-testid=history-chart-legend-entry]");
                return {
                    labels: [...chart.querySelectorAll(".mud-charts-yaxis text, .mud-charts-xaxis text")]
                        .filter(text => text.textContent.trim().length > 0).length,
                    boxLeft: box.left, boxRight: box.right, plotLeft: plot.left, plotRight: plot.right,
                    legendEntryRight: legendEntry.getBoundingClientRect().right
                };
            }
            """,
            await lines.ElementHandleAsync(),
            new() { Timeout = Timeout });
        var drawn = await drawing.JsonValueAsync<JsonElement>();

        // Assert
        Assert.Equal(0, drawn.GetProperty("labels").GetInt32());
        Assert.Matches(@"^\d+x\d+$", await lines.GetAttributeAsync("data-axes-labels"));
        var boxLeft = drawn.GetProperty("boxLeft").GetDouble();
        var boxRight = drawn.GetProperty("boxRight").GetDouble();
        Assert.InRange(drawn.GetProperty("plotLeft").GetDouble(), boxLeft - 2, boxLeft + 2);
        Assert.InRange(drawn.GetProperty("plotRight").GetDouble(), boxRight - 2, boxRight + 2);
        Assert.InRange(drawn.GetProperty("legendEntryRight").GetDouble(), boxRight - 2, boxRight + 2);
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-entry")).ToHaveCountAsync(1);
    }

    // A dialog is identified by its title, which names the series.
    private static ILocator GetHistoryDialog(IPage page, string label) =>
        page.Locator(".mud-dialog").Filter(new()
        {
            Has = page.Locator(".mud-dialog-title").GetByText($"History: {label}")
        });

    [Fact]
    public async Task WhenTheLinesOfAChartAreClicked_ThenTheHistoryDialogOfItsFirstLineOpens()
    {
        // Arrange
        var page = await OpenPageAsync(DesktopWidth);
        var lines = GetChart(page, "Chart speed").GetByTestId("history-chart-lines");

        // The lines open the history once the chart has found a history store.
        await Assertions.Expect(lines).ToHaveAttributeAsync("title", "Show history of Chart speed", new() { Timeout = Timeout });

        // Act
        await lines.ClickAsync();

        // Assert
        var dialog = GetHistoryDialog(page, "Chart speed");
        await Assertions.Expect(dialog.GetByTestId("property-history-dialog")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(dialog.GetByTestId("history-chart-view")).ToBeVisibleAsync(new() { Timeout = Timeout });

        // The chart of the dialog is shown once the script of its view has seen it placed, not by the fallback of its style.
        await Assertions.Expect(dialog.GetByTestId("history-chart-view")).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenAChartWithARangeABucketAndAnAggregationIsClicked_ThenTheHistoryDialogOpensWithThem()
    {
        // Arrange
        var page = await OpenPageAsync(DesktopWidth);
        var lines = GetChart(page, "Highest speed").GetByTestId("history-chart-lines");
        await Assertions.Expect(lines).ToHaveAttributeAsync("title", "Show history of Highest speed", new() { Timeout = Timeout });

        // Act
        await lines.ClickAsync();

        // Assert
        var dialog = GetHistoryDialog(page, "Highest speed");
        await Assertions.Expect(dialog.GetByTestId("history-chart-view")).ToBeVisibleAsync(new() { Timeout = Timeout });

        // The dialog scales while it opens, and a select that is read meanwhile can still be moving.
        await page.WaitForFunctionAsync(
            "() => [...document.querySelectorAll('.mud-dialog')].every(dialog => dialog.getAnimations().every(animation => animation.playState === 'finished'))",
            null,
            new() { Timeout = Timeout });
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Range" })).ToHaveTextAsync("Last 6 hours");
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Period" })).ToHaveTextAsync("10m");
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Aggregation" })).ToHaveTextAsync("Maximum");
    }

    [Fact]
    public async Task WhenALegendEntryIsClicked_ThenTheHistoryDialogOfItsSeriesOpens()
    {
        // Arrange
        var page = await OpenPageAsync(DesktopWidth);
        var entry = GetChart(page, "Chart speed").GetByTestId("history-chart-band-header")
            .GetByRole(AriaRole.Button, new() { Name = "Chart status" });
        await Assertions.Expect(entry).ToHaveAttributeAsync("title", "Show history of Chart status", new() { Timeout = Timeout });

        // Act
        await entry.ClickAsync();

        // Assert
        await Assertions.Expect(GetHistoryDialog(page, "Chart status").GetByTestId("property-history-dialog"))
            .ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetHistoryDialog(page, "Chart speed")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAChartDoesNotShowItsLegendValues_ThenItsEntriesHaveLabelsButNoValues()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var chart = GetChart(page, "Pair speed");

        // Assert - the click on an entry still opens the history, see WhenTheLegendEntryOfALineAfterTheFirstIsClicked_ThenTheHistoryDialogOfThatLineOpens.
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-entry")).ToHaveCountAsync(2, new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-entry").Last).ToHaveTextAsync("Pair target");
        await Assertions.Expect(chart.GetByTestId("history-chart-legend-value")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAChartDoesNotShowItsLegendValues_ThenItsBandHeaderIsTheLabelAlone()
    {
        // Arrange & Act
        var page = await OpenPageAsync(DesktopWidth);
        var header = GetChart(page, "Band status").GetByTestId("history-chart-band-header");

        // Assert - no colon is left without a value after it.
        await Assertions.Expect(header.GetByTestId("history-chart-legend-entry")).ToHaveTextAsync("Band status", new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheLegendEntryOfALineAfterTheFirstIsClicked_ThenTheHistoryDialogOfThatLineOpens()
    {
        // Arrange
        var page = await OpenPageAsync(DesktopWidth);
        var entry = GetChart(page, "Pair target").GetByTestId("history-chart-legend")
            .GetByRole(AriaRole.Button, new() { Name = "Pair target" });
        await Assertions.Expect(entry).ToHaveAttributeAsync("title", "Show history of Pair target", new() { Timeout = Timeout });

        // Act
        await entry.ClickAsync();

        // Assert
        await Assertions.Expect(GetHistoryDialog(page, "Pair target").GetByTestId("property-history-dialog"))
            .ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetHistoryDialog(page, "Pair speed")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenAChartIsClickedInInlineEditMode_ThenItIsSelectedAndNoDialogOpens()
    {
        // Arrange
        var page = await OpenPageAsync(DesktopWidth);
        var chart = GetChart(page, "Chart speed");
        var lines = chart.GetByTestId("history-chart-lines");
        await Assertions.Expect(lines).ToHaveAttributeAsync("title", "Show history of Chart speed", new() { Timeout = Timeout });
        await page.SwitchToInlineModeAsync();

        // In edit mode nothing in the chart offers the history.
        await Assertions.Expect(lines).Not.ToHaveAttributeAsync("title", "Show history of Chart speed", new() { Timeout = Timeout });
        await Assertions.Expect(chart.GetByRole(AriaRole.Button)).ToHaveCountAsync(0);

        // Act
        await lines.SelectWidgetAsync();

        // Assert
        await Assertions.Expect(page.Locator(".subject-component-wrapper.selected").GetByTestId("history-chart")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByTestId("property-history-dialog")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenABarChartIsInATabThatWasHidden_ThenItsBarsSpanItsBoxWhenTheTabIsOpened()
    {
        // Arrange
        var page = await OpenBarsPageAsync();

        // Act
        await page.GetByRole(AriaRole.Tab, new() { Name = "Bars tab" }).ClickAsync();
        var view = GetChart(page, "Tabbed energy").GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Assert - the bars of the first and the last day stand near the start and the end of the box, not squeezed into its middle.
        await page.WaitForFunctionAsync(
            """
            view => {
                const box = view.querySelector('[data-testid=history-chart-lines]').getBoundingClientRect();
                const bars = [...view.querySelectorAll('.mud-charts-bar-series path.mud-chart-bar')].map(bar => bar.getBoundingClientRect());
                if (box.width === 0 || bars.length < 7) return false;
                const left = Math.min(...bars.map(bar => bar.left));
                const right = Math.max(...bars.map(bar => bar.right));
                return right - left > box.width * 0.6;
            }
            """,
            await view.ElementHandleAsync(),
            new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenAChartInANarrowCellHasAMinHeight_ThenItsLinesAreThatHighInsteadOfHalfTheirWidth()
    {
        // Arrange & Act
        var page = await OpenAsync(BarsPageName, DesktopWidth);
        var withMinimum = GetChart(page, "With minimum").GetByTestId("history-chart-lines");
        var withoutMinimum = GetChart(page, "Without minimum").GetByTestId("history-chart-lines");
        await Assertions.Expect(withMinimum).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(withoutMinimum).ToBeVisibleAsync(new() { Timeout = Timeout });

        // Assert - the cell is narrower than 1200 pixels, so without a minimum the lines are half as high as wide.
        var with = (await withMinimum.BoundingBoxAsync())!;
        var without = (await withoutMinimum.BoundingBoxAsync())!;
        Assert.True(without.Width < 800, $"The cell is too wide for the test: {without.Width}");
        Assert.InRange(without.Height, without.Width / 2 - 2, without.Width / 2 + 2);
        Assert.InRange(with.Height, 419, 421);
    }

    // The bar chart queries once after its first render, and the increase of today needs two readings of the counter, so
    // the page is opened only when the store holds a reading above an earlier one.
    private async Task<IPage> OpenBarsPageAsync()
    {
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[BarsPageName]).Children[BarMotorName];
        var energy = motor.TryGetRegisteredProperty(nameof(Motor.Energy))!;
        double? first = null;
        await WaitUntilRecordedAsync(energy, point => (first ??= point.Number) is not null);
        await WaitUntilRecordedAsync(energy, point => point.Number > first);
        return await OpenAsync(BarsPageName, DesktopWidth);
    }

    // The chart queries once after its first render and then at most once a minute, so the page is opened only when the
    // stores hold a 10 s bucket in which the power of the motor was known throughout.
    private async Task<IPage> OpenIntegralPageAsync()
    {
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[BarsPageName]).Children[BarMotorName];
        var resolver = _fixture.ServerServices.GetRequiredService<SubjectPathResolver>();
        var path = motor.TryGetRegisteredProperty(nameof(Motor.Power))!.GetHistoryPath(resolver)
            ?? throw new InvalidOperationException("The motor is not in the graph");
        var registry = _fixture.ServerServices.GetRequiredService<IInterceptorSubjectContext>().GetService<ISubjectRegistry>();
        var bucket = TimeSpan.FromSeconds(10);

        // The condition is synchronous, so a poll starts a query and a later poll reads its result.
        Task<HistorySeries>? query = null;
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                if (query is { IsCompletedSuccessfully: true } &&
                    query.Result.Points.Any(point => point is HistoryIntegralPoint integral && integral.KnownDuration >= bucket))
                {
                    return true;
                }

                if (query is null || query.IsCompleted)
                {
                    var now = DateTimeOffset.UtcNow;
                    query = registry.KnownSubjects.Keys.OfType<IHistoryStore>().ToArray().QueryHistoryAsync(
                        new HistoryQuery(path, now.AddMinutes(-2), now, bucket, HistoryAggregations.Integral),
                        CancellationToken.None);
                }

                return false;
            },
            message: $"The history stores did not hold a 10 s bucket in which {path} was known throughout");
        return await OpenAsync(BarsPageName, DesktopWidth);
    }

    [Fact]
    public async Task WhenAChartShowsTheDeltaOfACounterPerDayWithoutAKind_ThenItDrawsOneBarPerDayEndingToday()
    {
        // Arrange & Act - the chart has no Kind, and Auto draws bars because its only line shows Delta of a counter.
        var page = await OpenBarsPageAsync();
        var view = GetChart(page, BarsLabel).GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Assert - one group per day of the range, each with one bar, labeled in the time zone of the browser.
        var chart = view.GetByTestId("history-chart-lines").Locator("svg").First;
        var bars = chart.Locator(".mud-charts-bar-series path.mud-chart-bar");
        await Assertions.Expect(bars).ToHaveCountAsync(7, new() { Timeout = Timeout });
        // Until the browser names its time zone the days are those of UTC, and the chart queries again once it does. The
        // days are taken in the browser on every poll, so a test that runs across midnight waits for the next query.
        await page.WaitForFunctionAsync(
            """
            labels => {
                const texts = [...labels.querySelectorAll('.mud-charts-xaxis text')].map(text => text.textContent.trim());
                const pad = number => String(number).padStart(2, '0');
                const days = [...Array(7).keys()].map(day => {
                    const date = new Date();
                    date.setDate(date.getDate() + day - 6);
                    return `${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
                });
                return texts.join() === days.join();
            }
            """,
            await chart.ElementHandleAsync(),
            new() { Timeout = Timeout });

        // A bar is a vertical path from the axis to its value, and the store recorded the counter today.
        var heights = await bars.EvaluateAllAsync<double[]>("paths => paths.map(path => path.getBBox().height)");
        Assert.True(heights[^1] > 0, $"The bar of today has no height: {string.Join(", ", heights)}");
        await Assertions.Expect(view.GetByTestId("history-chart-legend-note")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenABarSeriesIsNegated_ThenItsBarReachesDownFromTheAxis()
    {
        // Arrange & Act
        var page = await OpenBarsPageAsync();
        var view = GetChart(page, "Fed in").GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Assert - a bar is the path "M x zero L x value", and y grows downwards in an svg.
        var bars = view.GetByTestId("history-chart-lines").Locator("svg").First.Locator(".mud-charts-bar-series path.mud-chart-bar");
        await Assertions.Expect(bars).ToHaveCountAsync(14, new() { Timeout = Timeout });
        var ends = await bars.Last.EvaluateAsync<double[]>(
            "path => path.getAttribute('d').match(/-?[\\d.]+/g).map(Number)");
        Assert.True(ends[3] > ends[1], $"The bar of today does not reach down from the axis: {string.Join(", ", ends)}");
        // The legend shows the increase of today as recorded, without the sign of the bar.
        var legendValue = view.GetByTestId("history-chart-legend-entry").Filter(new() { HasText = "Fed in" })
            .GetByTestId("history-chart-legend-value");
        await Assertions.Expect(legendValue).ToHaveTextAsync(EnergyText, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenAChartShowsTheIntegralOfAPower_ThenItDrawsEnergyBarsNextToTheIncreaseOfTheCounter()
    {
        // Arrange & Act - the chart has no Kind, and Auto draws bars because every line shows a total.
        var page = await OpenIntegralPageAsync();
        var view = GetChart(page, "Integrated power").GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Assert - one bar per 10 s bucket of the hour and series, and the power of the motor fills the buckets it was
        // known in throughout. A bucket the store recorded only partly, such as the one it started in, is a gap.
        var bars = view.GetByTestId("history-chart-lines").Locator("svg").First.Locator(".mud-charts-bar-series path.mud-chart-bar");
        // The range ends now, so it touches 361 buckets unless now is on a bucket start.
        await Assertions.Expect(bars.Nth(719)).ToBeAttachedAsync(new() { Timeout = Timeout });

        // Each series has its own color, so the tallest bar of each color shows that both series drew a bar.
        var tallestByColor = await bars.EvaluateAllAsync<double[]>(
            """
            paths => {
                const tallest = new Map();
                for (const path of paths) {
                    const color = getComputedStyle(path).fill;
                    tallest.set(color, Math.max(tallest.get(color) ?? 0, path.getBBox().height));
                }
                return [...tallest.values()];
            }
            """);
        Assert.Equal(2, tallestByColor.Length);
        Assert.All(tallestByColor, height => Assert.True(height > 0, $"A series drew no bar: {string.Join(", ", tallestByColor)}"));

        // Integral is offered for a power in W, so the chart shows it rather than falling back to the average.
        await Assertions.Expect(view.GetByTestId("history-chart-legend-note")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

        // The legend shows the energy of the newest bucket in Wh, where the property is a power in W.
        var legendValue = view.GetByTestId("history-chart-legend-entry").Filter(new() { HasText = "Integrated power" })
            .GetByTestId("history-chart-legend-value");
        await Assertions.Expect(legendValue).ToHaveTextAsync(EnergyText, new() { Timeout = Timeout });
    }

    [Theory]
    [InlineData(PhoneWidth)]
    [InlineData(DesktopWidth)]
    public async Task WhenABarChartIsDrawn_ThenItsBarsAndLegendEndAtTheEdgeOfItsBoxAndThePageDoesNotScrollSideways(int width)
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        await page.SetViewportSizeAsync(width, 900);
        var view = GetChart(page, BarsLabel).GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Act - the right edges of the box, of the grid lines and of the legend, once the chart is drawn at its size.
        var edges = await (await page.WaitForFunctionAsync(
            """
            view => {
                const box = view.querySelector('[data-testid=history-chart-lines]').getBoundingClientRect();
                const grid = [...view.querySelectorAll('.mud-charts-grid path')]
                    .map(path => path.getBoundingClientRect())
                    .find(line => line.height < 1 && line.width > 0);
                const legend = view.querySelector('[data-testid=history-chart-legend]').getBoundingClientRect();
                const page = document.documentElement;
                return grid && Math.abs(grid.right - box.right) < 2 &&
                    [box.right, grid.right, legend.right, page.scrollWidth, page.clientWidth];
            }
            """,
            await view.ElementHandleAsync(),
            new() { Timeout = Timeout })).JsonValueAsync<double[]>();

        // Assert
        Assert.InRange(edges[2], edges[0] - 1, edges[0] + 1);
        Assert.Equal(edges[4], edges[3]);
    }

    [Fact]
    public async Task WhenABarChartHasMoreLabelsThanFit_ThenItsShownLabelsKeepTheirGapAndEndInsideTheBox()
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        var widget = GetChart(page, "Hourly energy");
        await Assertions.Expect(widget.GetByTestId("history-chart-view")).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Act - the labels are measured at several widths, because only some of them leave the newest label too close to the
        // one before it. Returns the width, the number of shown labels, the least gap between two of them, the gap before
        // the newest one, and how far that one ends before the edge of the box.
        var measurements = await widget.EvaluateAsync<double[][]>(
            """
            async (widget, timeout) => {
                const lines = widget.querySelector('[data-testid=history-chart-lines]');
                const start = performance.now();
                const results = [];
                for (let width = 320; width <= 960; width += 80) {
                    widget.style.width = `${width}px`;
                    let chart;
                    do {
                        if (performance.now() - start > timeout) {
                            throw new Error(`The chart was not drawn at a width of ${width} pixels.`);
                        }

                        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                        chart = lines.querySelector('svg');
                    } while (Math.abs(chart.viewBox.baseVal.width - parseFloat(getComputedStyle(chart).width)) > 1);

                    const labels = [...chart.querySelectorAll('.mud-charts-xaxis text')];
                    const shown = labels
                        .filter(label => getComputedStyle(label).visibility === 'visible')
                        .map(label => label.getBoundingClientRect());
                    const gaps = shown.slice(1).map((label, index) => label.left - shown[index].right);
                    const newest = labels[labels.length - 1].getBoundingClientRect();
                    results.push([width, shown.length, Math.min(...gaps.slice(0, -1), width), gaps.at(-1) ?? 0, lines.getBoundingClientRect().right - newest.right]);
                }

                return results;
            }
            """,
            Timeout);

        // Assert - the script of the chart keeps 8 pixels between two labels and 4 before the newest one, which it moves back
        // inside the box, less the rounding of their measured widths.
        Assert.All(measurements, measurement =>
        {
            var text = $"{measurement[0]} px wide: {measurement[1]} labels, least gap {measurement[2]:F1}, last gap {measurement[3]:F1}, end {measurement[4]:F1}";
            Assert.True(measurement[1] >= 2, text);
            Assert.True(measurement[2] >= 7, text);
            Assert.True(measurement[3] >= 3, text);
            Assert.True(measurement[4] >= -1, text);
        });
    }

    [Fact]
    public async Task WhenTheBoxOfABarChartIsResizedWhileTheBrowserIsBusy_ThenTheBarsAreDrawnAtTheSizeOfTheBox()
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        var widget = GetChart(page, BarsLabel);
        var view = widget.GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });

        // Act - MudChart reports the size of its box at once, and a second size within 200 ms only after them. The browser
        // is kept busy past that delayed report and the box is resized again in the same task, so the resize is reported
        // at once and the delayed report comes last, with the earlier width. Returns the widths of the box of the bars.
        var widths = await widget.EvaluateAsync<double[]>(
            """
            async widget => {
                const chart = () => widget.querySelector('[data-testid=history-chart-lines] svg');
                const width = () => parseFloat(getComputedStyle(chart()).width);
                const frame = () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                widget.style.width = '600px';
                await frame();
                widget.style.width = '500px';
                const earlier = width();
                await frame();
                const start = performance.now();
                while (performance.now() - start < 300) { }
                widget.style.width = '400px';
                return [earlier, width()];
            }
            """);

        // Assert - the bars are drawn at the earlier width once MudChart got its delayed report, and then at their box.
        var viewHandle = await view.ElementHandleAsync();
        const string IsDrawnAt =
            """
            ([view, width]) => {
                const chart = view.querySelector('[data-testid=history-chart-lines] svg');
                return Math.abs(chart.viewBox.baseVal.width - width) <= 1;
            }
            """;
        try
        {
            await page.WaitForFunctionAsync(IsDrawnAt, new object[] { viewHandle, widths[0] }, new() { Timeout = Timeout });
        }
        catch (TimeoutException)
        {
            Assert.Fail(
                "The bars were never drawn at the earlier width. If MudBlazor was just updated, it probably contains the fix of " +
                "https://github.com/MudBlazor/MudBlazor/pull/14615 and the workaround for it can go: OnDrawnSizeOutdated and Reference " +
                "of HistoryChartPlot, and the outdated size check in HistoryChartView.razor.js. Then drop this wait, the next one stays.");
        }

        await page.WaitForFunctionAsync(IsDrawnAt, new object[] { viewHandle, widths[1] }, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheBarOfTheSecondSeriesIsClicked_ThenTheHistoryDialogOfThatSeriesOpens()
    {
        // Arrange - the bars of a chart are its series one after the other, so the last is today's bar of the second.
        var page = await OpenBarsPageAsync();
        var view = GetChart(page, "Fed in").GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });
        var bars = view.Locator(".mud-charts-bar-series path.mud-chart-bar");
        await Assertions.Expect(bars).ToHaveCountAsync(14, new() { Timeout = Timeout });

        // Act - a bar is a stroke, which a click at the center of its box can miss.
        await bars.Last.DispatchEventAsync("click");

        // Assert
        await Assertions.Expect(GetHistoryDialog(page, "Fed in")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetHistoryDialog(page, "Taken")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenTheSameBarIsClickedAgainAndThenBesideTheBars_ThenItsDialogOpensAgainAndThenTheOneOfTheFirstSeries()
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        var chart = GetChart(page, "Fed in");
        var view = chart.GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });
        var bars = view.Locator(".mud-charts-bar-series path.mud-chart-bar");
        await Assertions.Expect(bars).ToHaveCountAsync(14, new() { Timeout = Timeout });

        // Act & Assert - MudChart reports a click on a series only when it differs from the last, which the chart rearms.
        foreach (var _ in Enumerable.Range(0, 2))
        {
            await bars.Last.DispatchEventAsync("click");
            var dialog = GetHistoryDialog(page, "Fed in");
            await Assertions.Expect(dialog).ToBeVisibleAsync(new() { Timeout = Timeout });
            await dialog.Locator(".mud-dialog-actions").GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await Assertions.Expect(dialog).ToHaveCountAsync(0, new() { Timeout = Timeout });
        }

        // The top left corner of the plot is beside every bar.
        await chart.GetByTestId("history-chart-lines").ClickAsync(new() { Position = new() { X = 60, Y = 5 } });
        await Assertions.Expect(GetHistoryDialog(page, "Taken")).ToBeVisibleAsync(new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheLineOfTheSecondSeriesIsClicked_ThenTheHistoryDialogOfThatSeriesOpens()
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        var chart = GetChart(page, "Mean speed");
        await GetReadyViewAsync(page, "Mean speed");
        var color = await GetSeriesColorAsync(chart, "Mean speed");
        var lines = chart.Locator("path.mud-chart-line");
        var index = await lines.EvaluateAllAsync<int>(
            "(paths, color) => paths.findIndex(path => getComputedStyle(path).stroke === color)", color);
        Assert.True(index >= 0, $"No line is drawn in {color}");

        // Act - a line is a stroke, which a click at the center of its box misses.
        await lines.Nth(index).DispatchEventAsync("click");

        // Assert
        await Assertions.Expect(GetHistoryDialog(page, "Mean speed")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetHistoryDialog(page, "Peak speed")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenABarChartIsClicked_ThenTheHistoryDialogOpensWithItsDaysAndDeltaAndDrawsBars()
    {
        // Arrange
        var page = await OpenBarsPageAsync();
        var lines = GetChart(page, BarsLabel).GetByTestId("history-chart-lines");
        await Assertions.Expect(lines).ToHaveAttributeAsync("title", $"Show history of {BarsLabel}", new() { Timeout = Timeout });

        // Act
        await lines.ClickAsync();

        // Assert
        var dialog = GetHistoryDialog(page, BarsLabel);
        await Assertions.Expect(dialog.GetByTestId("history-chart-view")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await page.WaitForFunctionAsync(
            "() => [...document.querySelectorAll('.mud-dialog')].every(dialog => dialog.getAnimations().every(animation => animation.playState === 'finished'))",
            null,
            new() { Timeout = Timeout });
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Range" })).ToHaveTextAsync("Last 7 days");
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Period" })).ToHaveTextAsync("Day");
        await Assertions.Expect(dialog.GetByRole(AriaRole.Combobox, new() { Name = "Aggregation" })).ToHaveTextAsync("Delta");
        await Assertions.Expect(dialog.Locator(".mud-charts-bar-series path.mud-chart-bar"))
            .ToHaveCountAsync(7, new() { Timeout = Timeout });
    }

    // The bars, or the segments of the stacks, of a chart. The svg of a bar chart has the same class.
    private static ILocator GetBars(ILocator view) =>
        view.GetByTestId("history-chart-lines").Locator("svg").First.Locator("path.mud-chart-bar");

    // Waits until the chart with the legend entry is drawn at its size.
    private static async Task<ILocator> GetReadyViewAsync(IPage page, string legendLabel)
    {
        var view = GetChart(page, legendLabel).GetByTestId("history-chart-view");
        await Assertions.Expect(view).ToHaveAttributeAsync("data-plot-ready", "", new() { Timeout = Timeout });
        return view;
    }

    // A line or a bar of a series is drawn in the color of the swatch of its legend entry.
    private static Task<string> GetSeriesColorAsync(ILocator chart, string legendLabel) =>
        chart.GetByTestId("history-chart-legend-entry").Filter(new() { HasText = legendLabel })
            .Locator("span[aria-hidden=true]").EvaluateAsync<string>("swatch => getComputedStyle(swatch).backgroundColor");

    // A bar or a segment of a stack is the path "M x start L x end" of a stroke as wide as the bar, and y grows downwards
    // in an svg. Read as x, start, end and width.
    private const string ReadBarsScript =
        """
        paths => paths.map(path => {
            const [x, start, , end] = path.getAttribute('d').match(/-?[\d.]+/g).map(Number);
            return [x, start, end, Number(path.getAttribute('stroke-width'))];
        })
        """;

    // The middle of the box of a bar in the viewport, where the mouse hits it once the bar is scrolled into view.
    private const string CenterScript =
        "element => { const box = element.getBoundingClientRect(); return [box.x + box.width / 2, box.y + box.height / 2]; }";

    // The stacked chart of the page draws two series up and a negated one down, and the bars of the other days are empty.
    private const string StackedLabel = "Imported";

    // Opens the page once the stacked chart is drawn with the three segments of today.
    private async Task<(IPage Page, ILocator View, ILocator Segments)> OpenStackedAsync()
    {
        var page = await OpenBarsPageAsync();
        var view = await GetReadyViewAsync(page, StackedLabel);
        var segments = GetBars(view);
        await Assertions.Expect(segments.Nth(2)).ToBeAttachedAsync(new() { Timeout = Timeout });
        return (page, view, segments);
    }

    [Fact]
    public async Task WhenAChartIsStacked_ThenTheSegmentsOfADayShareOneXAndTheNegatedOneReachesDown()
    {
        // Arrange & Act
        var (_, _, segments) = await OpenStackedAsync();
        var bars = await segments.EvaluateAllAsync<double[][]>(ReadBarsScript);

        // Assert - a day without a value has no segment of height 0, and one with a value has one per series, bottom to top.
        var days = bars.GroupBy(bar => bar[0]).Select(day => day.ToArray()).ToArray();
        Assert.All(days, day => Assert.Equal(3, day.Length));
        var (self, exported, imported) = (days[^1][0], days[^1][1], days[^1][2]);
        Assert.True(self[2] < self[1], $"The first segment does not reach up from the axis: {string.Join(", ", self)}");
        Assert.InRange(exported[1], self[2] - 1, self[2] + 1);
        Assert.True(exported[2] < exported[1], $"The second segment does not reach up from the first: {string.Join(", ", exported)}");
        Assert.InRange(imported[1], self[1] - 0.01, self[1] + 0.01);
        Assert.True(imported[2] > imported[1], $"The negated segment does not reach down from the axis: {string.Join(", ", imported)}");
    }

    [Fact]
    public async Task WhenAChartIsStacked_ThenAStackIsAboutAsWideAsAGroupOfBars()
    {
        // Arrange - the grouped and the stacked chart are as wide as the page and show the same seven days.
        var (page, _, stackedSegments) = await OpenStackedAsync();
        var groupedBars = GetBars(await GetReadyViewAsync(page, "Fed in"));
        await Assertions.Expect(groupedBars).ToHaveCountAsync(14, new() { Timeout = Timeout });

        // Act
        var stack = await stackedSegments.EvaluateAllAsync<double[][]>(ReadBarsScript);
        var group = await groupedBars.EvaluateAllAsync<double[][]>(ReadBarsScript);

        // Assert - the bars are the series one after the other, so today's group is the 7th and the 14th bar, and it spans
        // from the left edge of the first to the right edge of the second.
        var stackWidth = stack[^1][3];
        var groupWidth = group[13][0] + group[13][3] / 2 - (group[6][0] - group[6][3] / 2);
        Assert.InRange(stackWidth, groupWidth * 0.85, groupWidth * 1.15);
    }

    [Fact]
    public async Task WhenAStackedSegmentIsHovered_ThenItsTooltipNamesTheTotalOfItsBar()
    {
        // Arrange
        var (page, view, segments) = await OpenStackedAsync();
        var labels = view.Locator(".mud-chart-value-label");
        await Assertions.Expect(labels).ToHaveCountAsync(7, new() { Timeout = Timeout });
        await view.ScrollIntoViewIfNeededAsync();
        var center = await segments.Last.EvaluateAsync<double[]>(CenterScript);

        // Act - the segment of today below the axis.
        await page.Mouse.MoveAsync((float)center[0], (float)center[1]);

        // Assert - the total adds every segment with its sign, the same number as the value label above the stack.
        var total = await labels.Last.TextContentAsync();
        var tooltip = view.Locator(".mud-chart-tooltip");
        await Assertions.Expect(tooltip).ToContainTextAsync($"{StackedLabel}, ", new() { Timeout = Timeout });
        await Assertions.Expect(tooltip).ToContainTextAsync($", total {total}");
    }

    [Fact]
    public async Task WhenAStackedChartShowsValues_ThenEachDayHasOneLabelInsideThePlot()
    {
        // Arrange & Act
        var page = await OpenBarsPageAsync();
        var view = await GetReadyViewAsync(page, StackedLabel);
        var labels = view.Locator(".mud-chart-value-label");
        await Assertions.Expect(labels).ToHaveCountAsync(7, new() { Timeout = Timeout });

        // Assert - the distances of each label to the left, top, right and bottom edge of the plot, which the box of the
        // lines clips at the sides and the svg holds from top to bottom.
        var distances = await view.EvaluateAsync<double[][]>(
            """
            view => {
                const lines = view.querySelector('[data-testid=history-chart-lines]');
                const box = lines.getBoundingClientRect();
                const plot = lines.querySelector('svg').getBoundingClientRect();
                return [...lines.querySelectorAll('.mud-chart-value-label')].map(label => {
                    const bounds = label.getBoundingClientRect();
                    return [bounds.left - box.left, bounds.top - plot.top, box.right - bounds.right, plot.bottom - bounds.bottom];
                });
            }
            """);
        Assert.All(distances, label => Assert.True(label.Min() >= 0, $"A value label is outside the plot: {string.Join(", ", label)}"));

        // A day without a value is labeled 0 in the unit of the bars. Today has a value, so its label is the one above the
        // highest stack, which the distances above hold too.
        await Assertions.Expect(labels.Last).Not.ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^0( |$)"));
    }

    [Fact]
    public async Task WhenAStackedSeriesHasNoValueInADay_ThenItHasNoSegmentAndTheSegmentOfTheOtherOpensItsDialog()
    {
        // Arrange - the idle motor does not run, so its counter does not grow, and the chart draws it as a series.
        var page = await OpenBarsPageAsync();
        var chart = GetChart(page, "Idle");
        var view = await GetReadyViewAsync(page, "Idle");
        await Assertions.Expect(chart.GetByTestId("history-chart-legend").GetByRole(AriaRole.Button, new() { Name = "Idle" }))
            .ToHaveAttributeAsync("title", "Show history of Idle", new() { Timeout = Timeout });
        var segments = GetBars(view);
        await Assertions.Expect(segments).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await view.ScrollIntoViewIfNeededAsync();
        var center = await segments.EvaluateAsync<double[]>(CenterScript);

        // Act
        await page.Mouse.MoveAsync((float)center[0], (float)center[1]);
        await Assertions.Expect(view.Locator(".mud-chart-tooltip")).ToContainTextAsync("Running, ", new() { Timeout = Timeout });
        await page.Mouse.ClickAsync((float)center[0], (float)center[1]);

        // Assert
        await Assertions.Expect(GetHistoryDialog(page, "Running")).ToBeVisibleAsync(new() { Timeout = Timeout });
        await Assertions.Expect(GetHistoryDialog(page, "Idle")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    // The area chart queries once after its first render and then at most once a minute, so the page is opened only when
    // its first line has two 10 s buckets of different power, whose newest point is then away from the point of the
    // invisible series that spans the time axis at the first value. The other motor draws 300 W (speed 600 at 0.5 W per
    // speed) about 12 seconds after the host started, so that is what the first area test waits for. The fast motor steps
    // ten times as often and draws 900 W by then, which puts the line of the other inside its area. Returns the page once
    // the area chart is drawn, the chart and the color of its first line.
    private async Task<(IPage Page, ILocator Chart, string Color)> OpenAreaPageAsync()
    {
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[BarsPageName]).Children[BarMotorName];
        await WaitUntilRecordedAsync(
            motor.TryGetRegisteredProperty(nameof(Motor.Power))!, point => point.Number >= 300, DateTime.UtcNow + TestTimeouts.Default);
        var page = await OpenAsync(BarsPageName, DesktopWidth);
        var chart = GetChart(page, "Motor power");
        await GetReadyViewAsync(page, "Motor power");
        return (page, chart, await GetSeriesColorAsync(chart, "Motor power"));
    }

    [Fact]
    public async Task WhenAChartIsAnArea_ThenItsLineHasAFilledArea()
    {
        // Arrange & Act
        var (_, chart, color) = await OpenAreaPageAsync();

        // Assert - an area is a path filled at 0.4 opacity in the color of its line, which has no fill.
        var areas = chart.Locator("path.mud-chart-line[fill-opacity]");
        await Assertions.Expect(areas.First).ToBeAttachedAsync(new() { Timeout = Timeout });
        var fills = await areas.EvaluateAllAsync<string[]>(
            "paths => paths.map(path => `${getComputedStyle(path).fill} ${path.getAttribute('fill-opacity')}`)");
        Assert.Contains($"{color} 0.4", fills);
    }

    [Fact]
    public async Task WhenAPointOfTheFirstLineIsInsideTheAreaOfTheSecond_ThenHoveringItShowsTheTooltipOfTheFirstLine()
    {
        // Arrange - the area of the second line is drawn over the first line and its points.
        var (page, chart, color) = await OpenAreaPageAsync();
        await chart.ScrollIntoViewIfNeededAsync();
        // The newest point of the first line with a point of the second line above it, and no point of another series
        // near it that would take the hover.
        var ring = await (await page.WaitForFunctionAsync(
            """
            ([chart, color]) => {
                const points = [...chart.querySelectorAll('circle.mud-chart-hover-point')].map(point => ({
                    point, x: Number(point.getAttribute('cx')), y: Number(point.getAttribute('cy')),
                    isFirst: getComputedStyle(point).stroke === color
                }));
                const others = points.filter(other => !other.isFirst);
                const inside = points.filter(point => point.isFirst).reverse().find(point =>
                    others.some(other => other.x === point.x && other.y < point.y - 10) &&
                    !others.some(other => Math.hypot(other.x - point.x, other.y - point.y) < 12));
                if (!inside) return false;
                const box = inside.point.getBoundingClientRect();
                return [box.right - 0.5, box.y + box.height / 2];
            }
            """,
            new object[] { await chart.ElementHandleAsync(), color },
            new() { Timeout = Timeout })).JsonValueAsync<double[]>();

        // Act - a point is a ring without a fill, so the mouse is moved onto the ring rather than into it.
        await page.Mouse.MoveAsync((float)ring[0], (float)ring[1]);

        // Assert - a tooltip has the color of the series it belongs to.
        await Assertions.Expect(chart.Locator(".svg-tooltip rect")).ToHaveCSSAsync("fill", color, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenABarChartHasALineThatShowsNoTotal_ThenItShowsAnErrorThatNamesTheSeries()
    {
        // Arrange & Act
        var page = await OpenAsync(BarsPageName, DesktopWidth);
        var error = page.GetByTestId("widget-argument-error").Filter(new() { HasText = "Peak power" });

        // Assert
        await Assertions.Expect(error).ToHaveCountAsync(1, new() { Timeout = Timeout });
        await Assertions.Expect(error).ToHaveTextAsync(
            "Series 'Peak power' shows Maximum, which Kind 'Bar' cannot draw: use Delta for a counter or Integral for a power, or Kind=Line");
    }

    // The lowest label of the value axis of the chart, once the chart draws lines.
    private static async Task ExpectLowestLineValueLabelAsync(ILocator chart, string expected)
    {
        var plot = chart.GetByTestId("history-chart-lines").Locator("svg").First;
        await Assertions.Expect(plot.Locator(".mud-charts-timeseries-series").First).ToBeAttachedAsync(new() { Timeout = Timeout });
        await Assertions.Expect(plot.Locator(".mud-charts-yaxis text").First).ToHaveTextAsync(expected, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheKindOfAChartWithAnAxisMinimumChangesFromBarsToLines_ThenItDrawsTheLinesDownToTheMinimum()
    {
        // Arrange - the stacks reach down to the minimum of -1000 Wh through an invisible series, labeled in kWh.
        var chartSubject = (HistoryChart)((MarkdownFile)_fixture.GetDemoFolder().Children[BarsPageName]).Children["axisedit"];
        var page = await OpenBarsPageAsync();
        var chart = GetChart(page, "Axis edit");
        var view = await GetReadyViewAsync(page, "Axis edit");
        await Assertions.Expect(GetBars(view).First).ToBeAttachedAsync(new() { Timeout = Timeout });
        await Assertions.Expect(view.Locator(".mud-charts-yaxis text").First).ToHaveTextAsync("-1 kWh", new() { Timeout = Timeout });

        try
        {
            // Act - the view gets the new kind and its axis range before the query of the lines returns.
            chartSubject.Kind = HistoryChartKind.Line;

            // Assert
            await ExpectLowestLineValueLabelAsync(chart, "-1000");

            // Arrange - side-by-side bars from 5 Wh.
            chartSubject.AxisMinimum = 5;
            chartSubject.Kind = HistoryChartKind.Bar;
            await Assertions.Expect(GetBars(view)).ToHaveCountAsync(7, new() { Timeout = Timeout });

            // Act - a minimum below 0 is an error for side-by-side bars, which shows in place of the chart and its legend,
            // and lines take it.
            var error = page.GetByTestId("widget-argument-error").Filter(new() { HasText = "AxisMinimum below 0 does not apply to Kind=Bar" });
            chartSubject.AxisMinimum = -1000;
            await Assertions.Expect(error).ToHaveCountAsync(1, new() { Timeout = Timeout });
            chartSubject.Kind = HistoryChartKind.Line;

            // Assert
            await ExpectLowestLineValueLabelAsync(chart, "-1000");
            await Assertions.Expect(error).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        }
        finally
        {
            chartSubject.AxisMinimum = -1000;
            chartSubject.Kind = HistoryChartKind.StackedBar;
        }
    }

    [Fact]
    public async Task WhenTheRequestedRangeScalesBarsOfAFewWattHoursToKilowattHours_ThenTheTooltipOfABarDoesNotReadZero()
    {
        // Arrange - a 10 s bucket of the motor at 450 W holds 1.25 Wh, and AxisMaximum=1000 labels the axis in kWh.
        var page = await OpenIntegralPageAsync();
        var view = await GetReadyViewAsync(page, "Tiny energy");
        var bars = GetBars(view);
        await Assertions.Expect(bars.First).ToBeAttachedAsync(new() { Timeout = Timeout });

        // The newest bar with a height, which a bucket without a known power does not have.
        var index = await (await page.WaitForFunctionAsync(
            """
            view => {
                const bars = [...view.querySelector('[data-testid=history-chart-lines] svg').querySelectorAll('path.mud-chart-bar')];
                const heights = bars.map(bar => { const [, start, , end] = bar.getAttribute('d').match(/-?[\d.]+/g).map(Number); return start - end; });
                const index = heights.findLastIndex(height => height > 0);
                return index >= 0 ? index : null;
            }
            """,
            await view.ElementHandleAsync(),
            new() { Timeout = Timeout })).JsonValueAsync<int>();

        // Act - the bar is a fraction of a pixel high, which the mouse cannot hit.
        await bars.Nth(index).DispatchEventAsync("mouseover");

        // Assert
        await Assertions.Expect(view.Locator(".mud-chart-tooltip"))
            .ToContainTextAsync(new System.Text.RegularExpressions.Regex(@"\b0\.0*[1-9][0-9]* kWh"), new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheGraphChangesWithoutChangingTheSeries_ThenTheBandKeepsItsCurrentValueInItsHeader()
    {
        // Arrange
        var subjectFactory = _fixture.ServerServices.GetRequiredService<SubjectFactory>();
        var motor = (Motor)((MarkdownFile)_fixture.GetDemoFolder().Children[PageName]).Children[MotorName];
        var originalTargetSpeed = motor.TargetSpeed;
        var page = await OpenPageAsync(DesktopWidth);
        var chart = GetChart(page, "Chart speed");
        var bandEntry = chart.GetByTestId("history-chart-band-header").GetByTestId("history-chart-legend-entry");
        await Assertions.Expect(bandEntry).ToContainTextAsync("Chart status", new() { Timeout = Timeout });

        await _fixture.ReconcileStorageAsync();
        var folder = _fixture.GetDemoFolder();
        var originalChildren = folder.Children;
        var subject = subjectFactory.CreateSubject<HistoryValuesSubject>();

        try
        {
            // Act - a subject that comes and goes changes the paths of the graph but none of the series.
            folder.Children = new Dictionary<string, IInterceptorSubject>(originalChildren) { ["TransientSubject"] = subject };
            folder.Children = originalChildren;

            // A new speed renders the chart after the change of the paths.
            var speed = chart.GetByTestId("history-chart-legend").GetByTestId("history-chart-legend-value").First;
            var speedBefore = await speed.TextContentAsync();
            motor.TargetSpeed = originalTargetSpeed + 100;
            await Assertions.Expect(speed).Not.ToHaveTextAsync(speedBefore ?? string.Empty, new() { Timeout = Timeout });

            // Assert
            await Assertions.Expect(bandEntry).ToContainTextAsync("Chart status");
            await Assertions.Expect(bandEntry.GetByTestId("history-chart-legend-value")).Not.ToHaveTextAsync(MissingText);
            await Assertions.Expect(chart.GetByTestId("history-chart-legend").GetByText("Chart status")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        }
        finally
        {
            folder.Children = originalChildren;
            subjectFactory.DiscardSubject(subject);
            motor.TargetSpeed = originalTargetSpeed;
        }
    }

    // Written one value after the other, each once the one before it is recorded, because the store keeps only the last
    // of the values written within its buffer time. Null is a value recorded as empty, which breaks a line, and the
    // boolean is written as 1 for true.
    private static readonly (string Property, double?[] Values)[] RecordedValues =
    [
        (nameof(HistoryValuesSubject.Constant), [1200]),
        (nameof(HistoryValuesSubject.Single), [0.37]),
        (nameof(HistoryValuesSubject.CrossingZero), [-15, 5, 25]),
        (nameof(HistoryValuesSubject.Negative), [-80, -20, -50]),
        (nameof(HistoryValuesSubject.Large), [1_000_000, 3_500_000, 2_000_000]),
        (nameof(HistoryValuesSubject.Huge), [1e12, 5e12]),
        (nameof(HistoryValuesSubject.Small), [0.5, 0.501, 0.5005]),
        (nameof(HistoryValuesSubject.Decimal), [40.25, 46.75, 43.5]),
        (nameof(HistoryValuesSubject.Gapped), [10, null, 20, 30]),
        (nameof(HistoryValuesSubject.Fraction), [0.2, 0.9, 0.4]),
        (nameof(HistoryValuesSubject.Percent), [0.2, 0.9, 0.4]),
        (nameof(HistoryValuesSubject.LowPercent), [0.03, 0.11]),
        (nameof(HistoryValuesSubject.IsOn), [1, 0, 1]),
    ];

    private static readonly string[] LineChartLabels =
        [
            "Constant", "Single", "Crossing zero", "Low chart", "Negative", "Large", "Huge", "Small", "Decimal", "Gapped", "Fraction",
            "Percent", "Low percent", "Requested range", "Requested minimum", "Two scales", "Bucketed"
        ];

    // Values below one need a step of one, the smallest the chart takes; its default of 20 pinned them to the floor.
    private static readonly string[] ChartsBelowOne = ["Single", "Small", "Fraction"];

    private async Task RecordValuesAsync(HistoryValuesSubject subject, DateTime deadline)
    {
        // A sample of an earlier run is at the same path, so only one written after this run started counts. A value that
        // the subject already holds, from an earlier run of this process, writes nothing and is already recorded.
        var start = DateTimeOffset.UtcNow;
        var valueCount = RecordedValues.Max(entry => entry.Values.Length);
        for (var index = 0; index < valueCount; index++)
        {
            var written = RecordedValues
                .Where(entry => index < entry.Values.Length)
                .Select(entry =>
                {
                    var property = subject.TryGetRegisteredProperty(entry.Property)!;
                    var expected = entry.Values[index];
                    object? value = entry.Property == nameof(HistoryValuesSubject.IsOn) ? expected == 1 : expected;
                    var isChanged = !Equals(property.GetValue(), value);
                    property.SetValue(value);
                    return (Property: property, Expected: expected, IsChanged: isChanged);
                })
                .ToArray();

            foreach (var (property, expected, isChanged) in written)
            {
                await WaitUntilRecordedAsync(
                    property,
                    point => (!isChanged || point.Timestamp >= start) && point.Number == expected,
                    deadline);
            }
        }
    }

    [Theory]
    [InlineData(PhoneWidth)]
    [InlineData(DesktopWidth)]
    public async Task WhenValuesAreConstantNegativeLargeSmallOrBroken_ThenEveryAxisHasFewDistinctFiniteLabelsAndHoldsItsLines(int width)
    {
        // Arrange - the subject is a file of the test data, so that a pass of the storage keeps it.
        var deadline = DateTime.UtcNow + ValuesTestBudget;
        var subject = (HistoryValuesSubject)_fixture.GetDemoFolder().Children[ValuesSubjectName];
        await RecordValuesAsync(subject, deadline);

        // Act
        var page = await OpenAsync(ValuesPageName, width);
        await WaitUntilChartsAreDrawnAsync(page, deadline);
        Assert.True(
            _fixture.GetDemoFolder().Children.TryGetValue(ValuesSubjectName, out var current) && ReferenceEquals(current, subject),
            $"The storage replaced or dropped the subject {ValuesSubjectName} while the test ran, so the charts read another one");

        // Assert
        var valueLabelLimit = width == PhoneWidth ? 3 : 5;
        foreach (var label in LineChartLabels)
        {
            var layout = await GetLayoutAsync(page, label, deadline);
            var height = layout.Lines.Height;

            Assert.InRange(layout.ValueLabels.Length, 2, valueLabelLimit);
            Assert.Equal(layout.ValueLabels.Length, layout.ValueLabels.Distinct().Count());
            Assert.All(layout.ValueLabels, text => Assert.True(
                double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value),
                $"{label}: the value label '{text}' is no finite number"));
            Assert.All(layout.TimeLabels, text => Assert.DoesNotContain("NaN", text));
            Assert.Equal(layout.TimeLabels.Length, layout.TimeLabels.Distinct().Count());
            Assert.True(layout.LineTop >= 0 && layout.LineBottom <= height,
                $"{label}: the lines reach from {layout.LineTop} to {layout.LineBottom} in a chart {height} high");

            if (ChartsBelowOne.Contains(label))
            {
                Assert.Equal("1", layout.ValueLabels[^1]);
            }

            // A fraction in percent is drawn times 100 on an axis from 0 to 100.
            if (label == "Percent")
            {
                Assert.Equal(["0", "100"], [layout.ValueLabels[0], layout.ValueLabels[^1]]);
            }

            // AxisMaximum=20 takes the place of 100 for 3 % and 11 %, AxisMinimum=0 and AxisMaximum=100 hold 40.25 to
            // 46.75, and AxisMinimum=-100 reaches below -80, which MudChart reaches only through the invisible series.
            if (label == "Low percent")
            {
                Assert.Equal(["0", "20"], [layout.ValueLabels[0], layout.ValueLabels[^1]]);
            }

            if (label == "Requested range")
            {
                Assert.Equal(["0", "100"], [layout.ValueLabels[0], layout.ValueLabels[^1]]);
            }

            if (label == "Requested minimum")
            {
                Assert.Equal("-100", layout.ValueLabels[0]);
            }

            if (label == "Fraction")
            {
                Assert.True(layout.LineBottom - layout.LineTop >= 0.3 * height,
                    $"Fraction: 0.2 to 0.9 takes {layout.LineBottom - layout.LineTop} of {height} pixels");
            }
        }

        var bands = GetChart(page, "Only a band");
        await Assertions.Expect(bands.GetByTestId("history-chart-band")).ToBeVisibleAsync(new() { Timeout = GetRemainingMilliseconds(deadline) });
        await Assertions.Expect(bands.GetByTestId("history-chart-lines")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(bands.GetByTestId("history-chart-range")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("widget-argument-error")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
        await Assertions.Expect(page.GetByTestId("history-chart-query-error")).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });
    }

    [Fact]
    public async Task WhenALineChartWithAnAxisMinimumBecomesAnAreaAndALineAgain_ThenItsAxisReachesToZeroAndThenToTheMinimum()
    {
        // Arrange - 40.25 to 46.75 with AxisMinimum=20, which only the invisible series that holds the time axis reaches.
        var deadline = DateTime.UtcNow + ValuesTestBudget;
        var subject = (HistoryValuesSubject)_fixture.GetDemoFolder().Children[ValuesSubjectName];
        var chartSubject = (HistoryChart)((MarkdownFile)_fixture.GetDemoFolder().Children[ValuesPageName]).Children["areatoggle"];
        await RecordValuesAsync(subject, deadline);
        var page = await OpenAsync(ValuesPageName, DesktopWidth);
        var chart = GetChart(page, "Area toggle");
        await ExpectLowestLineValueLabelAsync(chart, "20");

        try
        {
            // Act & Assert - an area fills down to 0, so the axis reaches there without the minimum.
            chartSubject.Kind = HistoryChartKind.Area;
            await Assertions.Expect(chart.Locator("path.mud-chart-line[fill-opacity]").First).ToBeAttachedAsync(new() { Timeout = Timeout });
            await ExpectLowestLineValueLabelAsync(chart, "0");

            // Act & Assert - the line reaches down to the minimum again.
            chartSubject.Kind = HistoryChartKind.Line;
            await Assertions.Expect(chart.Locator("path.mud-chart-line[fill-opacity]")).ToHaveCountAsync(0, new() { Timeout = Timeout });
            await ExpectLowestLineValueLabelAsync(chart, "20");
        }
        finally
        {
            chartSubject.Kind = HistoryChartKind.Auto;
        }
    }

    [Fact]
    public async Task WhenTheInvisibleSeriesOfALineChartIsHovered_ThenNoTooltipNamesItsValue()
    {
        // Arrange - the series that holds the time axis to the window lies at AxisMinimum=-100 at both of its ends, a value
        // that was never recorded.
        var deadline = DateTime.UtcNow + ValuesTestBudget;
        var subject = (HistoryValuesSubject)_fixture.GetDemoFolder().Children[ValuesSubjectName];
        await RecordValuesAsync(subject, deadline);
        var page = await OpenAsync(ValuesPageName, DesktopWidth);
        var chart = GetChart(page, "Requested minimum");
        await ExpectLowestLineValueLabelAsync(chart, "-100");
        var corner = chart.Locator("circle.mud-chart-hover-point[stroke=transparent]").First;
        var recorded = chart.Locator("circle.mud-chart-hover-point:not([stroke=transparent])").Last;
        var tooltip = chart.Locator(".svg-tooltip");

        // Act
        await corner.DispatchEventAsync("mouseover");

        // Assert - the chart took the hover, which shows the point.
        await Assertions.Expect(corner).ToHaveAttributeAsync("opacity", "1", new() { Timeout = Timeout });
        await Assertions.Expect(tooltip).ToHaveCountAsync(0, new() { Timeout = AssertionTimeouts.Absence });

        // A recorded point still has its tooltip.
        await recorded.DispatchEventAsync("mouseover");
        await Assertions.Expect(tooltip).ToHaveCountAsync(1, new() { Timeout = Timeout });
    }

    [Fact]
    public async Task WhenTheFirstRecordedPointIsAtTheStartOfTheWindow_ThenHoveringItShowsItsTooltip()
    {
        // Arrange - the line of a window of today in days starts at the start of the day, where the invisible series that
        // holds the time axis to the window starts at the first value.
        var deadline = DateTime.UtcNow + ValuesTestBudget;
        var subject = (HistoryValuesSubject)_fixture.GetDemoFolder().Children[ValuesSubjectName];
        await RecordValuesAsync(subject, deadline);
        var page = await OpenAsync(ValuesPageName, DesktopWidth);
        var chart = GetChart(page, "Today");
        await GetReadyViewAsync(page, "Today");
        await chart.ScrollIntoViewIfNeededAsync();
        var color = await GetSeriesColorAsync(chart, "Today");
        // The points of a series are drawn in the order of its values, so the first is the oldest.
        var recorded = chart.Locator("circle.mud-chart-hover-point:not([stroke=transparent])").First;
        var corner = chart.Locator("circle.mud-chart-hover-point[stroke=transparent]").First;
        await Assertions.Expect(recorded).ToBeAttachedAsync(new() { Timeout = Timeout });
        Assert.Equal(await recorded.GetAttributeAsync("cx"), await corner.GetAttributeAsync("cx"));
        Assert.Equal(await recorded.GetAttributeAsync("cy"), await corner.GetAttributeAsync("cy"));
        var ring = await recorded.EvaluateAsync<double[]>(
            "point => { const box = point.getBoundingClientRect(); return [box.right - 0.5, box.y + box.height / 2]; }");

        // Act - the mouse is moved onto the ring, so the browser decides which of the two points takes the hover.
        await page.Mouse.MoveAsync((float)ring[0], (float)ring[1]);

        // Assert - a tooltip has the color of the series it belongs to.
        await Assertions.Expect(chart.Locator(".svg-tooltip rect")).ToHaveCSSAsync("fill", color, new() { Timeout = Timeout });
    }

    // Before a chart is measured: every chart on the page that shows lines has drawn them, and the page no longer grows,
    // since a page that still grows moves the charts and can add a scrollbar that narrows them.
    private static async Task WaitUntilChartsAreDrawnAsync(IPage page, DateTime deadline)
    {
        try
        {
            await page.WaitForFunctionAsync(
                """
                () => {
                    const lines = [...document.querySelectorAll("[data-testid=history-chart-lines]")]
                        .filter(element => element.getBoundingClientRect().height > 0);
                    const isDrawn = lines.length > 0 &&
                        lines.every(element => element.querySelector("svg .mud-charts-timeseries-series path") !== null);
                    const height = document.documentElement.scrollHeight;
                    const isStable = window.historyChartTestHeight === height;
                    window.historyChartTestHeight = height;
                    return isDrawn && isStable;
                }
                """,
                null,
                new() { Timeout = GetRemainingMilliseconds(deadline), PollingInterval = 250 });
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException("The charts of the page did not draw their lines, or the page kept growing", exception);
        }
    }
}
