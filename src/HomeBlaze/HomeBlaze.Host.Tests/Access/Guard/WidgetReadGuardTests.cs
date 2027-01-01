using System.Reflection;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Components;
using HomeBlaze.Cameras.Components;
using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Components;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Components;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// A widget shows a member of a subject only through <c>Permissions.Read</c>, <c>TryRead</c>, <c>ReadSubjects</c> or
/// <c>TryReadSubjects</c> of <see cref="UserPermissionsReadExtensions"/> with a getter lambda, or through a helper in
/// <see cref="CheckedHelpers"/>, except for a method of one whose name ends in <c>Unchecked</c>, so that a member the roles hide
/// stays hidden.
/// </summary>
/// <remarks>
/// <para>
/// Scans the compiled code of the widgets, not their sources: the sources do not tell whether <c>x.Title</c> is a member of
/// a subject, which needs the type of <c>x</c>, and a read can be written in many forms, such as a pattern, while the
/// compiled code has one call of the getter with its type for all of them, also in lambdas, async methods, base classes,
/// helper classes and child components. <see cref="MethodReadScan"/> then follows the value to its use. A getter lambda
/// counts as checked when the widget only passes it as the getter of a read method of the permissions, the lambda only
/// reads the property that the constant source text passed with it names, and <c>Read</c> or <c>TryRead</c> do not get a
/// value that holds subjects, such as a collection typed as a subject interface. The read method checks the property that
/// the text names before it runs the getter; at runtime it enforces only the form of the text, so that the lambda reads
/// the property its text names is checked here.
/// </para>
/// <para>
/// Every component registered as a widget is scanned. The project file references the libraries by their names, so a new
/// library is found as well, and a widget of a library with another name fails a test that compares the widgets with the
/// sources. Pages, edit and setup components are not scanned.
/// </para>
/// <para>
/// Not seen: reads in code of libraries that do not reference <c>HomeBlaze.Components.Abstractions</c>, such as an extension
/// method of a device library, inside the members of a subject itself, such as a derived property computed from hidden
/// ones, behind an interface or virtual call of another type, through reflection, <c>ToString</c> or another member of
/// <see cref="object"/>, or of data that a widget got from a service or keeps in a field; reads in the types that the lists
/// below leave out; and whether a widget that gets null for a hidden value shows a false one in its place, which the access
/// tests of the widgets check.
/// </para>
/// </remarks>
public partial class WidgetReadGuardTests
{
    private const string BlockReason =
        "A block of a page, or a part of one: its members are what its author wrote on the page. A value of another subject is shown through a path or expression, which is resolved and read for the viewer.";

    private const string PageTextReason = "The text of a page with its expressions, whose values are read for the viewer.";

    private const string ChartSeriesReason = "The property of a series is resolved only when the viewer is shown it and may read its history.";

    private const string StoreReason = "What a history store can answer, not a value. The chart queries only series whose history the viewer may read.";

    private const string CalculationErrorReason = "What is wrong with the expression that the author of the page wrote: it names parts and paths of the expression, never a value.";

    private const string ContentNameReason = "Names the block in the edit and delete dialogs of the layout, which only a person who may change the page opens.";

    private const string EndpointReason = "The endpoint number of a component is its key in the device, which the label shows only for a component the viewer is shown.";

    private const string UnitIdReason = "The unit id of a SunSpec unit is its key in Units, by which the widget orders the units the viewer is shown.";

    private const string UpsNameReason = "The name of a NUT UPS is its key in Devices, by which the widget orders the UPS the viewer is shown.";

    private const string RuleOrderReason = "Orders the rules that the widget shows, which it asks for only when the viewer is shown Rules.";

    // The full names of the types whose code is not followed, some of which are internal, each with the reason.
    private static readonly Dictionary<string, string> CheckedHelpers = new(StringComparer.Ordinal)
    {
        ["HomeBlaze.Components.SubjectComponent"] = "Renders another subject only when the viewer is shown it; its widget is scanned itself.",
        ["HomeBlaze.Services.SubjectPathResolver"] = "Resolves the paths of widgets only through members the viewer may read.",
        ["HomeBlaze.Services.SubjectPathResolverScopeExtensions"] = "Finds the names of the page for the path resolution, which checks the result.",
        ["HomeBlaze.Components.ValueReader"] = "Resolves a path and reads its value with the permissions of the viewer.",
        ["HomeBlaze.Services.RegisteredSubjectMethodExtensions"] = "Reads the declaration of an operation, and whether it is enabled, which the user interface shows for every operation that it shows.",
        ["HomeBlaze.Components.Controls.PropertyWriter"] = "Writes only what the viewer may write, and shows nothing.",
        ["HomeBlaze.Components.ConfigurationPersistenceExtensions"] = "Saves a change that was checked, and shows nothing.",
        ["HomeBlaze.Cameras.Components.Images.ImageRefresh"] = "Takes and holds the pictures of a camera for CameraImageView, which asks for them and shows them only while the viewer may see the camera.",
        ["HomeBlaze.Components.Operations.OperationInvoker"] = "Runs an operation the viewer may run and reads its declaration, such as its title, and the values that prefill its parameters only when the viewer may read them.",
    };

    // The subject types whose members every widget may read, each with the reason.
    private static readonly Dictionary<Type, string> UncheckedSubjects = new()
    {
        [typeof(Alert)] = BlockReason,
        [typeof(CameraTile)] = BlockReason,
        [typeof(CanvasLayout)] = BlockReason,
        [typeof(CanvasNode)] = BlockReason,
        [typeof(Card)] = BlockReason,
        [typeof(Control)] = BlockReason,
        [typeof(DoorLock)] = BlockReason,
        [typeof(ExpansionPanel)] = BlockReason,
        [typeof(ExpansionPanels)] = BlockReason,
        [typeof(FlowLayout)] = BlockReason,
        [typeof(Gauge)] = BlockReason,
        [typeof(GridCell)] = BlockReason,
        [typeof(GridLayout)] = BlockReason,
        [typeof(HistoryChart)] = BlockReason,
        [typeof(HistoryChartSeries)] = BlockReason,
        [typeof(Indicator)] = BlockReason,
        [typeof(OperationButton)] = BlockReason,
        [typeof(Progress)] = BlockReason,
        [typeof(Responsive)] = BlockReason,
        [typeof(Select)] = BlockReason,
        [typeof(Slider)] = BlockReason,
        [typeof(SubjectTable)] = BlockReason,
        [typeof(SubjectTableColumn)] = BlockReason,
        [typeof(Switch)] = BlockReason,
        [typeof(Tab)] = BlockReason,
        [typeof(TabLayout)] = BlockReason,
        [typeof(ValueList)] = BlockReason,
        [typeof(ValueMap)] = BlockReason,
        [typeof(ValueMapCase)] = BlockReason,
        [typeof(ValueRow)] = BlockReason,
        [typeof(ValueTile)] = BlockReason,
        [typeof(Widget)] = BlockReason,
        [typeof(ILinkScope)] = "Resolves a link that is written on a block for the page that holds it.",
        [typeof(HtmlSegment)] = PageTextReason,
        [typeof(MarkdownFragment)] = PageTextReason,
    };

    // The reads of single widgets, each with the reason.
    private static readonly Dictionary<(Type Widget, Type SubjectType, string Member), string> UncheckedReads = new()
    {
        [(typeof(AutomationWidget), typeof(Automation.Automation), nameof(Automation.Automation.Rules))] = RuleOrderReason,
        [(typeof(AutomationWidget), typeof(Automation.Automation), nameof(Automation.Automation.RuleOrder))] = RuleOrderReason,
        [(typeof(CalculatedValueWidget), typeof(CalculatedValue), "GetError()")] = CalculationErrorReason,
        [(typeof(CanvasLayoutWidget), typeof(ITitleProvider), nameof(ITitleProvider.Title))] = ContentNameReason,
        [(typeof(CanvasLayoutWidget), typeof(RegisteredSubjectProperty), "GetValue()")] = ContentNameReason,
        [(typeof(GridLayoutWidget), typeof(ITitleProvider), nameof(ITitleProvider.Title))] = ContentNameReason,
        [(typeof(GridLayoutWidget), typeof(RegisteredSubjectProperty), "GetValue()")] = ContentNameReason,
        [(typeof(HistoryChartWidget), typeof(RegisteredSubjectProperty), "GetValue()")] = ChartSeriesReason,
        [(typeof(Namotion.Devices.ZWave.HomeBlaze.ZWaveDeviceWidget), typeof(Namotion.Devices.ZWave.ZWaveComponent), nameof(Namotion.Devices.ZWave.ZWaveComponent.Endpoint))] = EndpointReason,
        [(typeof(Namotion.Devices.SunSpec.HomeBlaze.SunSpecDeviceWidget), typeof(Namotion.Devices.SunSpec.SunSpecUnit), nameof(Namotion.Devices.SunSpec.SunSpecUnit.UnitId))] = UnitIdReason,
        [(typeof(Namotion.Devices.Nut.HomeBlaze.NutServerWidget), typeof(Namotion.Devices.Nut.NutUps), nameof(Namotion.Devices.Nut.NutUps.Name))] = UpsNameReason,
        [(typeof(HistoryChartWidget), typeof(IHistoryStore), nameof(IHistoryStore.CoverageRanges))] = StoreReason,
        [(typeof(HistoryChartWidget), typeof(IHistoryStore), nameof(IHistoryStore.SupportedAggregations))] = StoreReason,
    };

    private static readonly string[] AssemblyPrefixes = ["HomeBlaze.", "Namotion.", "MyCompany."];

    private static readonly WidgetScan Scan = WidgetScan.Run();

    public static TheoryData<Type> Widgets() => [.. Scan.Reads.Keys];

    [Fact]
    public void WhenTheWidgetsAreCollected_ThenTheyAreTheWidgetsOfTheSources()
    {
        // Arrange
        var sourceWidgets = EnumerateWidgetSources(FindSourceDirectory()).Select(Path.GetFileNameWithoutExtension);

        // Act
        var widgets = Scan.Reads.Keys.Select(widget => widget.Name);

        // Assert
        Assert.Equal(sourceWidgets.Order(StringComparer.Ordinal), widgets.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Widgets))]
    public void WhenAWidgetIsScanned_ThenItReadsSubjectsOnlyThroughTheCheckedHelpers(Type widget)
    {
        // Act
        var uncheckedReads = Scan.Reads[widget]
            .Where(read => !UncheckedSubjects.ContainsKey(read.SubjectType) && !UncheckedReads.ContainsKey((widget, read.SubjectType, read.Member)))
            .Select(read => read.ToString())
            .Order(StringComparer.Ordinal)
            .ToList();

        // Assert
        Assert.True(
            uncheckedReads.Count == 0,
            $"Unchecked reads, use Permissions.Read, TryRead, ReadSubjects or TryReadSubjects with a getter such as 'static device => device.Title':{Environment.NewLine}{string.Join(Environment.NewLine, uncheckedReads)}");
    }

    [Fact]
    public void WhenTheWidgetsAreScanned_ThenEveryExceptionIsStillNeeded()
    {
        // Arrange
        var reads = Scan.Reads.SelectMany(pair => pair.Value.Select(read => (Widget: pair.Key, read.SubjectType, read.Member))).ToHashSet();

        // Act
        var unneededHelpers = CheckedHelpers.Keys.Except(Scan.UsedHelpers);
        var unneededSubjects = UncheckedSubjects.Keys.Except(reads.Select(read => read.SubjectType));
        var unneededReads = UncheckedReads.Keys.Except(reads);

        // Assert
        Assert.Empty(unneededHelpers);
        Assert.Empty(unneededSubjects);
        Assert.Empty(unneededReads);
    }

    internal static string FindSourceDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "HomeBlaze.Components.Abstractions")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("The HomeBlaze source directory was not found above " + AppContext.BaseDirectory);
    }

    internal static List<Assembly> LoadAssemblies() =>
        Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => AssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)) && !name.EndsWith(".Tests", StringComparison.Ordinal))
            .Select(Assembly.Load)
            .ToList();

    private static IEnumerable<string> EnumerateWidgetSources(string sourceDirectory) =>
        Directory.EnumerateDirectories(sourceDirectory)
            .Where(project => !project.EndsWith(".Tests", StringComparison.Ordinal))
            .SelectMany(project => new[] { "*.razor", "*.cs" }.SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories)))
            .Where(file => !BuildOutputPattern().IsMatch(file) && File.ReadLines(file).Any(line => WidgetAttributePattern().IsMatch(line)));

    [GeneratedRegex(@"[\\/](bin|obj)[\\/]")]
    private static partial Regex BuildOutputPattern();

    [GeneratedRegex(@"^\s*(@attribute\s+)?\[SubjectComponent\(SubjectComponentType\.Widget\b")]
    private static partial Regex WidgetAttributePattern();

    /// <summary>The unchecked reads by widget, and the names of the checked helpers that the widgets use.</summary>
    private sealed record WidgetScan(IReadOnlyDictionary<Type, IReadOnlySet<UncheckedRead>> Reads, IReadOnlySet<string> UsedHelpers)
    {
        public static WidgetScan Run()
        {
            var assemblies = LoadAssemblies();
            var componentsName = typeof(SubjectComponentAttribute).Assembly.GetName().Name;
            var componentAssemblies = assemblies
                .Where(assembly => assembly.GetReferencedAssemblies().Any(reference => reference.Name == componentsName))
                .ToHashSet();

            var usedHelpers = new HashSet<string>(StringComparer.Ordinal);
            var scanner = new ComponentReadScanner(componentAssemblies, new SubjectTypes(assemblies), type =>
            {
                if (type.FullName is not { } name || !CheckedHelpers.ContainsKey(name))
                {
                    return true;
                }

                usedHelpers.Add(name);
                return false;
            });
            var reads = componentAssemblies
                .SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.GetCustomAttributes<SubjectComponentAttribute>(inherit: false).Any(attribute => attribute.ComponentType == SubjectComponentType.Widget))
                .OrderBy(type => type.FullName, StringComparer.Ordinal)
                .ToDictionary(widget => widget, scanner.FindUncheckedReads);
            return new WidgetScan(reads, usedHelpers);
        }
    }
}
