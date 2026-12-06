using System.Reflection;
using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Components;
using HomeBlaze.Components.Controls;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// Every widget component of HomeBlaze.Components, hosted by <see cref="SubjectComponent"/> as a page does, renders again
/// when the permissions of the viewer change, and the disposed tree leaves no listener on the permissions. A widget reads
/// through the permissions without listening itself, so the new render comes from its host.
/// </summary>
public sealed class PermissionsComponentTests : WidgetAccessTestBase
{
    private readonly WidgetTestGraph _graph;

    public PermissionsComponentTests()
    {
        _graph = WidgetTestGraph.Create(this, "Text");

        // The diagram of a canvas measures itself through its script after it rendered, which a test has not.
        ComponentFactories.Add<CanvasDiagram>(() => new UnmeasuredDiagram());
    }

    public static TheoryData<Type> WidgetComponentTypes()
    {
        var data = new TheoryData<Type>();
        foreach (var componentType in DiscoverWidgetComponentTypes().Keys)
        {
            data.Add(componentType);
        }

        return data;
    }

    [Fact]
    public void WhenTheWidgetComponentsAreDiscovered_ThenSomeAreFound()
    {
        // Act
        var componentTypes = DiscoverWidgetComponentTypes();

        // Assert
        Assert.NotEmpty(componentTypes);
    }

    [Theory]
    [MemberData(nameof(WidgetComponentTypes))]
    public void WhenThePermissionsChange_ThenTheHostedWidgetRendersAgain(Type componentType)
    {
        // Arrange
        var widget = RenderHostedWidget(componentType);
        var renderCount = widget.RenderCount;

        // Act
        Permissions.RaiseChanged();

        // Assert
        widget.WaitForAssertion(() => Assert.True(widget.RenderCount > renderCount, componentType.Name));
    }

    [Theory]
    [MemberData(nameof(WidgetComponentTypes))]
    public async Task WhenTheHostedWidgetIsDisposed_ThenNothingListensForChanges(Type componentType)
    {
        // Arrange
        RenderHostedWidget(componentType);
        Assert.NotEqual(0, Permissions.ChangedSubscriberCount);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(0, Permissions.ChangedSubscriberCount);
    }

    [Fact]
    public async Task WhenAComponentOverridesTheReactionToChangedPermissions_ThenItRunsOnTheRenderThread()
    {
        // Arrange
        var component = Render<ReactingComponent>(parameters => parameters
            .Add(reacting => reacting.RenderDispatcher, Renderer.Dispatcher));

        // Act
        await Task.Run(Permissions.RaiseChanged);

        // Assert
        component.WaitForAssertion(() => Assert.Equal(1, component.Instance.ReactionCount));
        Assert.Equal(1, component.Instance.ReactionOnRenderThreadCount);
    }

    protected override async ValueTask DisposeFixturesAsync()
    {
        await _graph.DisposeAsync();
    }

    private IRenderedComponent<IComponent> RenderHostedWidget(Type componentType)
    {
        var subject = _graph.CreateWidget(DiscoverWidgetComponentTypes()[componentType], WidgetTestGraph.MissingPath);
        if (subject is ValueList list && componentType == typeof(ValueRowWidget))
        {
            // The graph puts a row into a list, which hosts the row as a widget of its own only while the page is edited.
            subject = list.Values.Single();
        }

        var host = _graph.RenderWidget(subject);
        return host.FindComponents<IComponent>().Single(component => component.Instance.GetType() == componentType);
    }

    // The widget components, each with the subject type it renders.
    private static Dictionary<Type, Type> DiscoverWidgetComponentTypes()
    {
        var types = new Dictionary<Type, Type>();
        foreach (var componentType in typeof(Widget).Assembly.GetTypes())
        {
            foreach (var attribute in componentType.GetCustomAttributes<SubjectComponentAttribute>(inherit: false))
            {
                if (attribute.ComponentType == SubjectComponentType.Widget)
                {
                    types[componentType] = attribute.SubjectType;
                }
            }
        }

        return types;
    }

    private sealed class ReactingComponent : PermissionsComponentBase
    {
        [Parameter]
        public Dispatcher RenderDispatcher { get; set; } = null!;

        public int ReactionCount { get; private set; }

        public int ReactionOnRenderThreadCount { get; private set; }

        protected override void OnPermissionsChanged() => _ = InvokeAsync(() =>
        {
            if (RenderDispatcher.CheckAccess())
            {
                ReactionOnRenderThreadCount++;
            }

            ReactionCount++;
        });
    }

    private sealed class UnmeasuredDiagram : CanvasDiagram
    {
        protected override Task OnAfterRenderAsync(bool first_render) => Task.CompletedTask;
    }
}
