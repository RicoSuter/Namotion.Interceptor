using System.Reflection;
using Bunit;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Preferences;
using HomeBlaze.Host.Services.Display;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Components.Files;
using HomeBlaze.Storage.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace HomeBlaze.Host.Tests;

/// <summary>The bUnit context of the tests that render the subject browser and its panes: the services of the browser, without its subjects.</summary>
public abstract class BrowserTestContext : WidgetAccessTestBase
{
    /// <param name="additionalComponentAssemblies">Assemblies with edit and display components, which the browser finds besides those of the storage components.</param>
    protected BrowserTestContext(params Assembly[] additionalComponentAssemblies)
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var typeProvider = new TypeProvider().AddAssembly(typeof(MarkdownFileEditComponent).Assembly);
        foreach (var assembly in additionalComponentAssemblies)
        {
            typeProvider.AddAssembly(assembly);
        }

        Services.AddSingleton(new SubjectComponentRegistry(typeProvider));
        Services.AddScoped<ISubjectEditService, SubjectEditService>();
        Services.AddSingleton<PropertyRowLayoutService>();
        Services.AddSingleton<MetadataLinkResolver>();
        Services.AddSingleton<IMetadataNotesFormat, MetadataNotesFormat>();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor());
        Services.AddSingleton<BrowserPreferences>();
        AddBunitPersistentComponentState();
    }
}
