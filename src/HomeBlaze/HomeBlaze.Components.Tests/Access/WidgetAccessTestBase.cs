using Bunit;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// The bUnit context of a test of what a widget shows a viewer: MudBlazor without a popover provider, loose JavaScript
/// interop, and <see cref="Permissions"/> as the permissions of the viewer. Linked into the test projects of the libraries with widgets, as
/// <see cref="TestUserPermissions"/> is.
/// </summary>
public abstract class WidgetAccessTestBase : BunitContext, IAsyncLifetime
{
    protected WidgetAccessTestBase()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<IUserPermissions>(Permissions);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    /// <summary>Gets the permissions of the viewer, which a test changes before it renders.</summary>
    protected TestUserPermissions Permissions { get; } = new();

    public virtual Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await DisposeFixturesAsync();
    }

    /// <summary>Disposes what the test created, after the bUnit services are disposed.</summary>
    protected virtual ValueTask DisposeFixturesAsync() => ValueTask.CompletedTask;

    /// <summary>Registers the subject, so that its members can be checked for the viewer.</summary>
    protected static TSubject Attach<TSubject>(TSubject subject)
        where TSubject : IInterceptorSubject
    {
        subject.Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        return subject;
    }

    /// <summary>Gets the registered member <paramref name="propertyName"/> of an attached subject.</summary>
    protected static RegisteredSubjectProperty Member(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;
}
