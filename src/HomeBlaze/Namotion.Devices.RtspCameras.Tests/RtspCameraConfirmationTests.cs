using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Devices.RtspCameras.Tests;

public class RtspCameraConfirmationTests
{
    [Theory]
    [InlineData("Move", true)]
    [InlineData("Move to position", true)]
    [InlineData("Stop", false)]
    public void WhenOperationTurnsTheCamera_ThenItRequiresConfirmation(string title, bool expected)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);
        var camera = new RtspCamera(NullLogger<RtspCamera>.Instance);

        // Act
        ((IInterceptorSubject)camera).Context.AddFallbackContext(context);

        // Assert
        var operation = camera.TryGetRegisteredSubject()!.GetAllMethods(browsableOnly: true).Single(method => method.Title == title);
        Assert.Equal(expected, operation.RequiresConfirmation);
    }
}
