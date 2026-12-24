using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor.Blazor;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>Renders the dialog of the energy manager of a <see cref="TestInstallation"/>, with texts for en-US or another culture.</summary>
internal sealed class EditorTestHost : IAsyncDisposable
{
    private readonly CultureScope _culture;
    private readonly BunitContext _bunit = new();
    private readonly BunitJSModuleInterop _module;

    public EditorTestHost(TestInstallation installation, string culture = "en-US")
    {
        _culture = new CultureScope(culture);
        Installation = installation;
        _bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        _module = _bunit.JSInterop.SetupModule("./_content/HomeBlaze.Energy.Blazor/Editing/EnergyManagerEditComponent.razor.js");
        _module.Mode = JSRuntimeMode.Loose;
        _bunit.Services.AddMudServices();
        _bunit.Services.AddBlazorSubjectTracking();
        _bunit.Services.AddSingleton<TimeProvider>(installation.Time);
        _bunit.Services.AddSingleton(installation.Resolver);
        _bunit.Services.AddSingleton(installation.CreateSerializer());
        _bunit.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        Popovers = _bunit.Render<MudPopoverProvider>();
        Editor = _bunit.Render<EnergyManagerEditComponent>(parameters => parameters.Add(editor => editor.Subject, installation.Manager));
    }

    public TestInstallation Installation { get; }

    /// <summary>Where the opened lists are.</summary>
    public IRenderedComponent<MudPopoverProvider> Popovers { get; }

    public IRenderedComponent<EnergyManagerEditComponent> Editor { get; }

    /// <summary>The scripts that were called.</summary>
    public IEnumerable<string> Scripts => _bunit.JSInterop.Invocations.Select(invocation => invocation.Identifier);

    /// <summary>The ids of the fields that got the focus from the dialog.</summary>
    public IEnumerable<object?> FocusedFields => _module.Invocations["focusField"].Select(invocation => invocation.Arguments[0]);

    /// <summary>Lets the browser say whether a date has only some of its parts. It gives no text for such a date, as for an empty one.</summary>
    public void SetDateIncomplete(bool isIncomplete) => _module.Setup<bool>("isIncomplete", _ => true).SetResult(isIncomplete);

    /// <summary>Finds the input of a setting in a section.</summary>
    public IElement FindInput(EditSection section, string setting, int index = 0) =>
        Editor.FindAll($"[data-testid=energy-edit-{section.ToString().ToLowerInvariant()}] input[id$='-{setting}']")[index];

    /// <summary>What has to be corrected or is still needed, in the order of the list behind the line below the settings.</summary>
    public string[] GetProblems() => [.. Editor.FindAllById("energy-edit-problem").Select(problem => problem.Text())];

    /// <summary>The texts below all fields.</summary>
    public string[] GetHelpTexts() => [.. Editor.FindAll(".mud-input-helper-text").Select(element => element.Text())];

    public Task TypeAsync(EditSection section, string setting, string text, int index = 0) => FindInput(section, setting, index).InputAsync(text);

    public Task ClickAsync(string testId, int index = 0) => Editor.FindAll($"[data-testid={testId}]")[index].ClickAsync();

    public Task SaveAsync() => Editor.InvokeAsync(() => Editor.Instance.SaveAsync(CancellationToken.None));

    public async ValueTask DisposeAsync()
    {
        await _bunit.DisposeAsync();
        _culture.Dispose();
    }
}
