using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Components;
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

    /// <summary>Gets the values that <paramref name="rendered"/> shows in its large typography.</summary>
    protected static string[] GetValues(IRenderedComponent<IComponent> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    /// <summary>
    /// Gets the text that <paramref name="rendered"/> shows, without any attribute. Compare a hidden value against this, not against
    /// the markup: MudBlazor writes random GUIDs into element ids, so a value of hex digits such as 4321 appears in the markup by chance.
    /// </summary>
    protected static string ShownText(IRenderedComponent<IComponent> rendered) =>
        string.Concat(rendered.Nodes.Select(node => node.TextContent));

    /// <summary>
    /// Gets the text and the attribute values of <paramref name="rendered"/>, except the generated ids and the references to them. Use it
    /// where a hidden value could leak through an attribute such as <c>value</c>, <c>title</c>, <c>aria-label</c> or <c>max</c>.
    /// </summary>
    protected static string ShownTextAndAttributes(IRenderedComponent<IComponent> rendered)
    {
        var parts = new List<string> { ShownText(rendered) };
        foreach (var element in rendered.Nodes.SelectMany(node => node.DescendantsAndSelf<IElement>()))
        {
            parts.AddRange(element.Attributes
                .Where(attribute => !IdAttributeNames.Contains(attribute.Name))
                .Select(attribute => attribute.Value));
        }

        return string.Join('\n', parts);
    }

    private static readonly HashSet<string> IdAttributeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "for", "list", "aria-controls", "aria-labelledby", "aria-describedby", "aria-owns", "aria-activedescendant"
    };
}
