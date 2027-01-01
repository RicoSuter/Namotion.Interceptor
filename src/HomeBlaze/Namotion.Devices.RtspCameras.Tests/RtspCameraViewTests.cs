using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.RtspCameras.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Devices.RtspCameras.Tests;

public class RtspCameraViewTests
{
    [Fact]
    public async Task WhenViewIsInvoked_ThenTheViewerOfTheCallerShowsTheCamera()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance);
        ((IInterceptorSubject)camera).Context.AddFallbackContext(context);
        var viewer = new TestCameraViewer();
        await using var services = new ServiceCollection().AddSingleton<ICameraViewer>(viewer).BuildServiceProvider();
        var view = camera.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: true).Single(method => method.Title == "View");

        // Act
        var invocation = view.InvokeAsync(null, services, CancellationToken.None);

        // Assert
        Assert.Same(camera, Assert.Single(viewer.Sources));
        Assert.False(invocation.IsCompleted);
        viewer.Close();
        await invocation;
        Assert.Equal(MethodKind.Operation, view.Kind);
        Assert.True(view.RequiresUserInterface);
        Assert.Equal("Fullscreen", view.Icon);
        Assert.Equal("Shows the camera in full screen.", view.Description);
    }
}
