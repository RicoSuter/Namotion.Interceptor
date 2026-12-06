using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// A widget shows no value that the viewer may not read. It renders only when its subject is shown, and it shows no subject
/// that the viewer may not see: not the one a reference leads to, not a row of a table and not the bound subject of a text.
/// </summary>
public sealed partial class WidgetReadAccessTests : BunitContext, IAsyncLifetime
{
    private const string Text = "VISIBLE-VALUE-4410";
    private const string PathPlaceholder = "{path}";

    private const string LayoutReason = "Pure layout: it shows the widgets inside it and binds no path.";
    private const string ValueMapReason = "Shows nothing on a viewed page: its cases are evaluated by the widgets that refer to the map.";

    // How each widget type is bound to a member of the root, so that the widget can show it when it may. Without a binder,
    // every path argument of the widget is set to the path.
    private static readonly Dictionary<Type, WidgetBinding> Bindings = new()
    {
        [typeof(Card)] = new(nameof(AccessTestDevice.Text), static (widget, path) => ((Card)widget).Title = "{{ " + path + " }}"),
        [typeof(Control)] = new(nameof(AccessTestDevice.Text)),
        [typeof(DoorLock)] = new(nameof(AccessTestDevice.Lock)),
        [typeof(Gauge)] = new(nameof(AccessTestDevice.Level)),
        [typeof(Indicator)] = new(nameof(AccessTestDevice.Flag)),
        [typeof(OperationButton)] = new(nameof(AccessTestDevice.Stop)),
        [typeof(Progress)] = new(nameof(AccessTestDevice.Level)),
        [typeof(Select)] = new(nameof(AccessTestDevice.Mode)),
        [typeof(Slider)] = new(nameof(AccessTestDevice.Level)),
        [typeof(SubjectTable)] = new(nameof(AccessTestDevice.Devices)),
        [typeof(Switch)] = new(nameof(AccessTestDevice.Flag)),
        [typeof(ValueRow)] = new(nameof(AccessTestDevice.Text)),
        [typeof(ValueTile)] = new(nameof(AccessTestDevice.Text)),
        [typeof(Widget)] = new(nameof(AccessTestDevice.Lock)),
    };

    // The widget types that bind nothing a viewer could be refused, each with the reason.
    private static readonly Dictionary<Type, string> ExcludedTypes = new()
    {
        [typeof(Alert)] = "Shows a fixed icon and the widget inside it; binds no path.",
        [typeof(CanvasLayout)] = LayoutReason,
        [typeof(ExpansionPanels)] = LayoutReason + " The titles of its panels are plain text.",
        [typeof(FlowLayout)] = LayoutReason,
        [typeof(GridLayout)] = LayoutReason,
        [typeof(HostSystem)] = "Binds no path: it shows the states of its own subject, each only when it may, see its own tests below.",
        [typeof(Responsive)] = LayoutReason,
        [typeof(TabLayout)] = LayoutReason,
        [typeof(ValueList)] = "Lists value rows, which the sweep covers as ValueRow.",
        [typeof(ValueMap)] = ValueMapReason,
        [typeof(ValueMapCase)] = ValueMapReason,
    };

    private readonly TestUserPermissions _permissions = new();
    private readonly WidgetTestGraph _graph;

    public WidgetReadAccessTests()
    {
        _graph = WidgetTestGraph.Create(this, Text);
        Services.AddSingleton<IUserPermissions>(_permissions);
    }

    public static TheoryData<Type> WidgetSubjectTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var type in DiscoverWidgetSubjectTypes())
        {
            if (!ExcludedTypes.ContainsKey(type))
            {
                data.Add(type);
            }
        }

        return data;
    }

    // Every widget type, also those that bind nothing: the host renders none of them for a subject the viewer may not see.
    public static TheoryData<Type> AllWidgetSubjectTypes() => [.. DiscoverWidgetSubjectTypes()];

    // The widgets that show the text of a string value.
    public static TheoryData<Type> ValueShowingWidgetTypes() =>
        [typeof(ValueTile), typeof(Gauge), typeof(Indicator), typeof(Control), typeof(ValueRow)];

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _graph.DisposeAsync();
    }

    [Fact]
    public void WhenTheWidgetTypesAreDiscovered_ThenEachIsBoundOrExcludedWithAReason()
    {
        // Act
        var discovered = DiscoverWidgetSubjectTypes();

        // Assert
        Assert.DoesNotContain(discovered, type => !Bindings.ContainsKey(type) && !ExcludedTypes.ContainsKey(type));
        Assert.DoesNotContain(Bindings.Keys.Concat(ExcludedTypes.Keys), type => !discovered.Contains(type));
        Assert.Empty(Bindings.Keys.Intersect(ExcludedTypes.Keys));
    }

    [Theory]
    [MemberData(nameof(WidgetSubjectTypes))]
    public void WhenAWidgetIsBoundToAMemberTheUserMayNotRead_ThenItRendersAsForAPathThatLeadsNowhere(Type widgetType)
    {
        // Arrange
        var binding = GetBinding(widgetType);
        _permissions.CannotRead.Add(_graph.GetProperty(binding.Member));

        // Act
        var hidden = RenderBound(widgetType, WidgetTestGraph.PathOf(binding.Member));
        var missing = RenderBound(widgetType, WidgetTestGraph.MissingPath);

        // Assert
        Assert.Equal(missing, hidden);
    }

    [Theory]
    [MemberData(nameof(WidgetSubjectTypes))]
    public void WhenAWidgetIsBoundToAMemberTheUserMayRead_ThenItRendersOtherwiseThanForAPathThatLeadsNowhere(Type widgetType)
    {
        // Arrange
        var binding = GetBinding(widgetType);

        // Act
        var readable = RenderBound(widgetType, WidgetTestGraph.PathOf(binding.Member));
        var missing = RenderBound(widgetType, WidgetTestGraph.MissingPath);

        // Assert
        Assert.NotEqual(missing, readable);
    }

    [Theory]
    [MemberData(nameof(AllWidgetSubjectTypes))]
    public void WhenTheUserMayNotSeeTheSubjectOfAWidget_ThenItRendersAsForNoSubject(Type widgetType)
    {
        // Arrange
        var widget = _graph.CreateWidget(widgetType, WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));
        _permissions.NotVisible.Add(widget);

        // Act
        var hidden = _graph.RenderWidget(widget).Markup;
        var none = RenderWithoutSubject();

        // Assert
        Assert.Equal(none, hidden);
    }

    [Theory]
    [MemberData(nameof(ValueShowingWidgetTypes))]
    public void WhenAWidgetIsBoundToAStringTheUserMayRead_ThenTheValueRenders(Type widgetType)
    {
        // Arrange
        var widget = _graph.CreateWidget(widgetType, WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));

        // Act
        var rendered = _graph.RenderWidget(widget);

        // Assert
        Assert.Contains(Text, rendered.Markup);
    }

    [Theory]
    [InlineData(typeof(Gauge), nameof(AccessTestDevice.Level), 0.8)]
    [InlineData(typeof(Progress), nameof(AccessTestDevice.Level), 0.8)]
    [InlineData(typeof(Slider), nameof(AccessTestDevice.Level), 0.8)]
    [InlineData(typeof(Switch), nameof(AccessTestDevice.Flag), false)]
    [InlineData(typeof(Select), nameof(AccessTestDevice.Mode), AccessTestMode.Off)]
    public void WhenTheUserIsShownAValueOtherwiseThanItIs_ThenTheWidgetRendersTheShownValue(Type widgetType, string member, object shownValue)
    {
        // Arrange
        var path = WidgetTestGraph.PathOf(member);
        var property = _graph.GetProperty(member);
        _permissions.ShownValues[property] = shownValue;
        var shown = RenderBound(widgetType, path);
        _permissions.ShownValues.Clear();

        // Act
        property.SetValue(shownValue);
        var actual = RenderBound(widgetType, path);

        // Assert
        Assert.Equal(actual, shown);
    }

    [Fact]
    public void WhenTheLabelOfAWidgetReadsAPropertyTheUserMayNotRead_ThenItsValueNeverRenders()
    {
        // Arrange
        _permissions.CannotRead.Add(_graph.GetProperty(nameof(AccessTestDevice.Text)));
        var tile = (ValueTile)_graph.CreateWidget(typeof(ValueTile), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Flag)));
        tile.Label = "Label {{ subject/" + nameof(AccessTestDevice.Text) + " }}";

        // Act
        var rendered = _graph.RenderWidget(tile);

        // Assert
        Assert.Contains("Label", rendered.Markup);
        Assert.DoesNotContain(Text, rendered.Markup);
    }

    [Fact]
    public void WhenTheOperationsOfASwitchAreHidden_ThenItRendersAsForOperationsThatLeadNowhere()
    {
        // Arrange
        var stop = WidgetTestGraph.PathOf(nameof(AccessTestDevice.Stop));
        _permissions.CannotRead.Add(_graph.GetProperty(nameof(AccessTestDevice.Stop)));

        // Act
        var hidden = RenderSwitch(stop, stop);
        var missing = RenderSwitch(WidgetTestGraph.MissingPath, WidgetTestGraph.MissingPath);

        // Assert
        Assert.Equal(missing, hidden);
    }

    [Theory]
    [InlineData(nameof(AccessTestLock.LockState))]
    [InlineData(nameof(AccessTestLock.DoorState))]
    public void WhenAStateOfADoorLockIsHidden_ThenTheLockRendersAsWithoutThatState(string stateName)
    {
        // Arrange
        var path = WidgetTestGraph.PathOf(nameof(AccessTestDevice.Lock));
        var doorLock = _graph.Device.Lock!;
        var readable = _graph.RenderWidget(_graph.CreateWidget(typeof(DoorLock), path)).Markup;
        _permissions.CannotRead.Add(WidgetTestGraph.GetProperty(doorLock, stateName));
        var hidden = _graph.RenderWidget(_graph.CreateWidget(typeof(DoorLock), path)).Markup;
        _permissions.CannotRead.Clear();

        // Act
        if (stateName == nameof(AccessTestLock.LockState))
        {
            doorLock.LockState = null;
        }
        else
        {
            doorLock.DoorState = null;
        }

        var withoutState = _graph.RenderWidget(_graph.CreateWidget(typeof(DoorLock), path)).Markup;

        // Assert
        Assert.Equal(Normalize(withoutState, path), Normalize(hidden, path));
        Assert.NotEqual(Normalize(readable, path), Normalize(hidden, path));
    }

    [Fact]
    public void WhenTheTitleOfALockIsHidden_ThenTheTileIsLabeledWithItsPath()
    {
        // Arrange
        var path = WidgetTestGraph.PathOf(nameof(AccessTestDevice.Lock));
        var shown = _graph.RenderWidget(_graph.CreateWidget(typeof(DoorLock), path)).Markup;
        _permissions.CannotRead.Add(WidgetTestGraph.GetProperty(_graph.Device.Lock!, nameof(AccessTestLock.Title)));

        // Act
        var hidden = _graph.RenderWidget(_graph.CreateWidget(typeof(DoorLock), path)).Markup;

        // Assert
        Assert.Contains("Front door", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Front door", hidden, StringComparison.Ordinal);
        Assert.Contains(path, hidden, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheTitleOfARowIsHidden_ThenTheTableNamesTheRowByItsIndex()
    {
        // Arrange
        var table = (SubjectTable)_graph.CreateWidget(typeof(SubjectTable), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Devices)));
        table.Columns = [];
        var row = _graph.Device.Devices[0];
        var shownName = _graph.RenderWidget(table).Find("[data-testid=subject-table-link]").TextContent.Trim();
        _permissions.CannotRead.Add(WidgetTestGraph.GetProperty(row, nameof(AccessTestRow.Title)));

        // Act
        var hiddenName = _graph.RenderWidget(table).Find("[data-testid=subject-table-link]").TextContent.Trim();

        // Assert
        Assert.Equal(row.Title, shownName);
        Assert.Equal("0", hiddenName);
    }

    [Fact]
    public void WhenACellOfATableIsHidden_ThenItRendersAsACellOfAPropertyTheRowsDoNotHave()
    {
        // Arrange
        const string unknown = "Unknown";
        foreach (var row in _graph.Device.Devices)
        {
            _permissions.CannotRead.Add(WidgetTestGraph.GetProperty(row, nameof(AccessTestRow.Secret)));
        }

        // Act
        var hidden = Normalize(RenderTable(nameof(AccessTestRow.Secret)), nameof(AccessTestRow.Secret));
        var missing = Normalize(RenderTable(unknown), unknown);

        // Assert
        Assert.Equal(missing, hidden);
        Assert.DoesNotContain("secret", hidden);
    }

    [Fact]
    public void WhenTheUserLosesReadAccess_ThenTheWidgetRendersAgainWithoutTheValue()
    {
        // Arrange
        var widget = _graph.CreateWidget(typeof(ValueTile), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));
        var rendered = _graph.RenderWidget(widget);
        Assert.Contains(Text, rendered.Markup);

        // Act
        _permissions.CannotRead.Add(_graph.GetProperty(nameof(AccessTestDevice.Text)));
        _permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.DoesNotContain(Text, rendered.Markup));
    }

    [Fact]
    public void WhenTheViewerLosesSightOfTheSubjectOfAWidget_ThenTheWidgetRendersAgainAsForNoSubject()
    {
        // Arrange
        var widget = _graph.CreateWidget(typeof(ValueTile), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));
        var rendered = _graph.RenderWidget(widget);
        Assert.Contains(Text, rendered.Markup);

        // Act
        _permissions.NotVisible.Add(widget);
        _permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.Equal(RenderWithoutSubject(), rendered.Markup));
    }

    [Fact]
    public void WhenAReferenceLeadsToASubjectTheViewerMayNotSee_ThenItRendersAsForAPathThatLeadsNowhere()
    {
        // Arrange
        var path = WidgetTestGraph.PathOf(nameof(AccessTestDevice.Lock));
        var shown = RenderReference(path);
        _permissions.NotVisible.Add(_graph.Device.Lock!);

        // Act
        var hidden = RenderReference(path);
        var missing = RenderReference(WidgetTestGraph.MissingPath);

        // Assert
        Assert.Equal(missing, hidden);
        Assert.NotEqual(missing, shown);
    }

    [Fact]
    public void WhenATableListsASubjectTheViewerMayNotSee_ThenItHasNoRowForIt()
    {
        // Arrange
        _permissions.NotVisible.Add(_graph.Device.Devices[0]);
        var table = _graph.CreateWidget(typeof(SubjectTable), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Devices)));

        // Act
        var rendered = _graph.RenderWidget(table).Markup;

        // Assert
        Assert.DoesNotContain("Pump", rendered);
        Assert.Contains("Fan", rendered);
    }

    [Fact]
    public void WhenATextShowsTheBoundSubjectAndTheViewerMayNotSeeIt_ThenTheSubjectIsMissing()
    {
        // Arrange
        var subjectName = typeof(AccessTestDevice).FullName!;
        var tile = (ValueTile)_graph.CreateWidget(typeof(ValueTile), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));
        tile.Label = "Owner {{ subject }}";
        var shown = _graph.RenderWidget(tile).Markup;
        _permissions.NotVisible.Add(_graph.Device);

        // Act
        var hidden = _graph.RenderWidget(tile).Markup;

        // Assert
        Assert.Contains(subjectName, shown);
        Assert.DoesNotContain(subjectName, hidden);
        Assert.Contains("Owner", hidden);
    }

    [Fact]
    public void WhenATabIsHidden_ThenTheTabLayoutDoesNotNameIt()
    {
        // Arrange
        var layout = _graph.CreateSubject<TabLayout>();
        var shownTab = _graph.CreateSubject<Tab>();
        shownTab.Title = "Open tab";
        var hiddenTab = _graph.CreateSubject<Tab>();
        hiddenTab.Title = "Secret tab";
        layout.Tabs = [shownTab, hiddenTab];
        _graph.Device.Widget = layout;
        _permissions.NotVisible.Add(hiddenTab);

        // Act
        var rendered = _graph.RenderWidget(layout);

        // Assert
        Assert.Contains("Open tab", rendered.Markup);
        Assert.DoesNotContain("Secret tab", rendered.Markup);
    }

    [Fact]
    public void WhenATabIsHiddenAfterTheTabLayoutRendered_ThenItRendersAgainWithoutNamingIt()
    {
        // Arrange
        var layout = _graph.CreateSubject<TabLayout>();
        var shownTab = _graph.CreateSubject<Tab>();
        shownTab.Title = "Open tab";
        var hiddenTab = _graph.CreateSubject<Tab>();
        hiddenTab.Title = "Secret tab";
        layout.Tabs = [shownTab, hiddenTab];
        _graph.Device.Widget = layout;
        var rendered = _graph.RenderWidget(layout);
        Assert.Contains("Secret tab", rendered.Markup);

        // Act
        _permissions.NotVisible.Add(hiddenTab);
        _permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.DoesNotContain("Secret tab", rendered.Markup));
        Assert.Contains("Open tab", rendered.Markup);
    }

    [Fact]
    public void WhenAnExpansionPanelIsHidden_ThenTheExpansionPanelsDoNotNameIt()
    {
        // Arrange
        var layout = _graph.CreateSubject<ExpansionPanels>();
        var shownPanel = _graph.CreateSubject<ExpansionPanel>();
        shownPanel.Title = "Open panel";
        var hiddenPanel = _graph.CreateSubject<ExpansionPanel>();
        hiddenPanel.Title = "Secret panel";
        layout.Panels = [shownPanel, hiddenPanel];
        _graph.Device.Widget = layout;
        _permissions.NotVisible.Add(hiddenPanel);

        // Act
        var rendered = _graph.RenderWidget(layout);

        // Assert
        Assert.Contains("Open panel", rendered.Markup);
        Assert.DoesNotContain("Secret panel", rendered.Markup);
    }

    [Fact]
    public void WhenTheProcessOfAHostSystemIsHidden_ThenTheHostSystemWidgetDoesNotShowIt()
    {
        // Arrange
        var host = _graph.CreateSubject<HostSystem>();
        _graph.Device.Widget = host;
        var shown = _graph.RenderWidget(host).Markup;
        _permissions.NotVisible.Add(host.Process);

        // Act
        var hidden = _graph.RenderWidget(host).Markup;

        // Assert
        Assert.Contains("Process:", shown);
        Assert.DoesNotContain("Process:", hidden);
        Assert.Contains("Uptime", hidden);
    }

    [Fact]
    public void WhenValuesOfAHostSystemAreNotReadable_ThenTheHostSystemWidgetDoesNotShowThem()
    {
        // Arrange
        var host = _graph.CreateSubject<HostSystem>();
        host.Name = "Basement Server";
        _graph.Device.Widget = host;
        var shown = _graph.RenderWidget(host).Markup;
        _permissions.CannotRead.Add(host.TryGetRegisteredProperty(nameof(HostSystem.Title))!);
        _permissions.CannotRead.Add(host.TryGetRegisteredProperty(nameof(HostSystem.Process))!);

        // Act
        var hidden = _graph.RenderWidget(host).Markup;

        // Assert
        Assert.Contains("Basement Server", shown);
        Assert.Contains("Process:", shown);
        Assert.DoesNotContain("Basement Server", hidden);
        Assert.DoesNotContain("Process:", hidden);
        Assert.Contains("Uptime", hidden);
    }

    [Fact]
    public void WhenTheUsageOfAHostSystemIsNotReadable_ThenItsBarIsLeftOutAndNotShownAsEmpty()
    {
        // Arrange
        var host = _graph.CreateSubject<HostSystem>();
        _graph.Device.Widget = host;
        host.TryGetRegisteredProperty(nameof(HostSystem.CpuUsage))!.SetValue(0.4m);
        var shownBars = _graph.RenderWidget(host).FindComponents<MudProgressLinear>().Count;
        _permissions.CannotRead.Add(host.TryGetRegisteredProperty(nameof(HostSystem.CpuUsage))!);

        // Act
        var hidden = _graph.RenderWidget(host);

        // Assert
        Assert.Equal(shownBars - 1, hidden.FindComponents<MudProgressLinear>().Count);
        Assert.Contains("CPU " + ValueReader.MissingText, hidden.Markup, StringComparison.Ordinal);
    }

    // Every subject type that a widget component of HomeBlaze.Components renders, however it is bound.
    private static HashSet<Type> DiscoverWidgetSubjectTypes()
    {
        var types = new HashSet<Type>();
        foreach (var component in typeof(Widget).Assembly.GetTypes())
        {
            foreach (var attribute in component.GetCustomAttributes<SubjectComponentAttribute>(inherit: false))
            {
                if (attribute.ComponentType == SubjectComponentType.Widget)
                {
                    types.Add(attribute.SubjectType);
                }
            }
        }

        return types;
    }

    private static WidgetBinding GetBinding(Type widgetType) =>
        Bindings.TryGetValue(widgetType, out var binding)
            ? binding
            : throw new InvalidOperationException(
                $"Bind {widgetType.Name} to a member of {nameof(AccessTestDevice)} in {nameof(Bindings)}, or exclude it with a reason.");

    private string RenderBound(Type widgetType, string path)
    {
        var widget = _graph.CreateWidget(widgetType, path);
        GetBinding(widgetType).Bind?.Invoke(widget, path);
        return Normalize(_graph.RenderWidget(widget).Markup, path);
    }

    private string RenderWithoutSubject() =>
        Render<SubjectComponent>(parameters => parameters
            .Add(component => component.Subject, null)
            .Add(component => component.Type, SubjectComponentType.Widget)).Markup;

    private string RenderReference(string path)
    {
        var widget = _graph.CreateWidget(typeof(Widget), path);
        return Normalize(_graph.RenderWidget(widget).Markup, path);
    }

    private string RenderSwitch(string on, string off)
    {
        var widget = (Switch)_graph.CreateWidget(typeof(Switch), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Flag)));
        widget.On = on;
        widget.Off = off;
        return Normalize(Normalize(_graph.RenderWidget(widget).Markup, on), off);
    }

    private string RenderTable(string columnProperty)
    {
        var table = (SubjectTable)_graph.CreateWidget(typeof(SubjectTable), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Devices)));
        table.Columns[0].Label = "Column";
        table.Columns[0].Property = columnProperty;
        return _graph.RenderWidget(table).Markup;
    }

    // The path shows where a value is missing, and the identifiers MudBlazor and the renderer generate differ from render to render.
    private static string Normalize(string markup, string path) =>
        GeneratedIdentifier().Replace(markup.Replace(path, PathPlaceholder, StringComparison.Ordinal), "$1=\"\"");

    private sealed record WidgetBinding(string Member, Action<IInterceptorSubject, string>? Bind = null);

    [GeneratedRegex("(?<=\\s)(id|for|aria-labelledby|aria-describedby|aria-controls|blazor:[A-Za-z]+)=\"[^\"]*\"")]
    private static partial Regex GeneratedIdentifier();
}
