using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Components.Tests;

public class SubjectComponentNamePropertiesTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Theory]
    [InlineData(typeof(DeviceWidget), true)]
    [InlineData(typeof(TextWidget), false)]
    public void WhenAnUnregisteredSubjectIsSelectable_ThenOnlyAWidgetThatIsNoTextRendersAgainWhenThePathsChange(
        Type componentType, bool expected)
    {
        // Arrange
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([componentType]);
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted);
        _context.Services.AddSingleton(new SubjectComponentRegistry(typeProvider));
        _context.Services.AddSingleton(Mock.Of<ISubjectEditService>());
        _context.Services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        var scope = ReadPropertyRecorder.Start();

        // Act
        var component = _context.Render<SubjectComponent>(parameters => parameters
            .Add(widget => widget.Subject, new PersistedDevice())
            .Add(widget => widget.Type, SubjectComponentType.Widget)
            .Add(widget => widget.IsEditing, true)
            .AddCascadingValue(new WidgetSelection()));
        var reads = scope.GetPropertiesAndDispose();

        // Assert: a render follows the version of the paths by reading it
        Assert.True(component.Instance.IsSelectable);
        Assert.Equal(expected, reads.Any(property => property.Subject is SubjectPathsVersion));
    }

    [SubjectComponent(SubjectComponentType.Widget, typeof(PersistedDevice))]
    private sealed class DeviceWidget : ComponentBase
    {
        [Parameter]
        public IInterceptorSubject? Subject { get; set; }
    }

    [SubjectComponent(SubjectComponentType.Widget, typeof(PersistedDevice))]
    private sealed class TextWidget : ComponentBase, ITextBlockWidget
    {
        [Parameter]
        public IInterceptorSubject? Subject { get; set; }
    }
}
