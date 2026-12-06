using System.Reflection;
using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Preferences;
using HomeBlaze.Host.Services.Display;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Blazor.Files;
using HomeBlaze.Storage.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Host.Tests;

/// <summary>The bUnit context of the tests that render the subject browser and its panes: the services of the browser, without its subjects.</summary>
public abstract class BrowserTestContext : WidgetAccessTestBase
{
    protected BrowserTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var typeProvider = new TypeProvider();
        foreach (var assembly in ComponentAssemblies)
        {
            typeProvider.AddAssembly(assembly);
        }

        Services.AddSingleton(new SubjectComponentRegistry(typeProvider));
        Services.AddSingleton<PropertyRowLayoutService>();
        Services.AddSingleton<MetadataLinkResolver>();
        Services.AddSingleton<IMetadataNotesFormat, MetadataNotesFormat>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        Services.AddSingleton<BrowserPreferences>();
        AddBunitPersistentComponentState();
    }

    /// <summary>Gets the assemblies whose edit and display components the browser finds. Called from the constructor, so it must not read the state of the test.</summary>
    protected virtual IEnumerable<Assembly> ComponentAssemblies => [typeof(MarkdownFileEditComponent).Assembly];
}
