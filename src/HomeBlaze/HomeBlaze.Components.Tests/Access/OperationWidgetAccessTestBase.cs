using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Operations;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// The bUnit context of a test of the controls of a widget that run an operation: JavaScript calls are answered loosely, and the message boxes
/// of the operation are recorded in <see cref="ShownMessages"/>. Linked into the test projects of the libraries with such widgets.
/// </summary>
public abstract class OperationWidgetAccessTestBase : WidgetAccessTestBase
{
    protected OperationWidgetAccessTestBase()
    {
        JSInterop.Mode = Bunit.JSRuntimeMode.Loose;

        var dialogs = new Mock<IDialogService>();
        dialogs
            .Setup(service => service.ShowMessageBoxAsync(It.IsAny<MessageBoxOptions>(), It.IsAny<DialogOptions?>()))
            .ReturnsAsync((MessageBoxOptions options, DialogOptions? _) =>
            {
                ShownMessages.Add(options);
                return IsDialogFailing ? throw new ObjectDisposedException("circuit") : true;
            });
        Services.AddSingleton(dialogs.Object);
        Services.AddScoped<ISubjectOperationService, SubjectOperationService>();
    }

    /// <summary>Gets the message boxes the widgets showed.</summary>
    protected List<MessageBoxOptions> ShownMessages { get; } = [];

    /// <summary>Gets or sets whether showing a message box fails the way it does when the circuit of the viewer is gone.</summary>
    protected bool IsDialogFailing { get; set; }

    /// <summary>Creates a context that registers the operations of the subjects as members, as the host does.</summary>
    protected static IInterceptorSubjectContext CreateContextWithOperations() =>
        InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(
                () => new MethodPropertyInitializer(),
                handler => handler is MethodPropertyInitializer);
}
