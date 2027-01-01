using System.Runtime.CompilerServices;
using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Components.Pages;
using HomeBlaze.E2E.Tests.Models;
using HomeBlaze.Host;
using HomeBlaze.Services;
using HomeBlaze.Storage;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Components;
using HomeBlaze.Storage.Components.Files;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Toolbelt.Blazor.Extensions.DependencyInjection;

namespace HomeBlaze.E2E.Tests.Pages;

/// <summary>
/// The page component in bUnit over a storage in a temporary directory, without a browser and a server.
/// </summary>
internal sealed class PageTestContext : IAsyncDisposable
{
    private readonly BunitContext _context = new();
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("homeblaze-pages-");
    private readonly List<IHostedService> _startedServices = [];
    private readonly BunitJSModuleInterop _editorModule;
    private readonly JSRuntimeInvocationHandler<string?> _editorText;
    private IRenderedComponent<MudPopoverProvider>? _popovers;
    private IRenderedComponent<MudDialogProvider>? _dialogs;
    private IRenderedComponent<PathsVersionWitness>? _witness;

    private PageTestContext()
    {
        // A text area stands in for Monaco, which needs a browser.
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _editorModule = _context.JSInterop.SetupModule("./_content/HomeBlaze.Storage.Components/Files/MarkdownSourceEditor.razor.js");
        _editorModule.Mode = JSRuntimeMode.Loose;
        _editorModule.Setup<bool>("isCoarsePointer").SetResult(true);
        _editorText = _editorModule.Setup<string?>("getTextAreaText", _ => true);

        var rootPath = Path.Combine(_directory.FullName, "Root.json");
        Directory.CreateDirectory(Path.Combine(_directory.FullName, "Files"));
        File.WriteAllText(rootPath,
            """{ "$type": "HomeBlaze.Storage.FluentStorageContainer", "storageType": "disk", "connectionString": "Files", "enableFileWatching": false }""");

        var services = _context.Services;
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection([KeyValuePair.Create<string, string?>("HomeBlaze:RootConfigFile", rootPath)])
            .Build());
        services.AddHomeBlazeHost();
        services.AddHomeBlazeStorage();
        services.AddHotKeys2();
        services.AddScoped<PageEditModeChoice>();

        // Last, because it closes the registration of services.
        _context.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    public FluentStorageContainer Storage => (FluentStorageContainer)_context.Services.GetRequiredService<RootManager>().Root!;

    /// <summary>
    /// Completes with the first exception that no component handled, which would end the circuit. Read it before the next
    /// event of the page, which starts it again.
    /// </summary>
    public Task<Exception> UnhandledException => _context.Renderer.UnhandledException;

    public static async Task<PageTestContext> StartAsync()
    {
        var context = new PageTestContext();
        await context.StartServicesAsync();
        return context;
    }

    private async Task StartServicesAsync()
    {
        _context.Services.GetRequiredService<TypeProvider>()
            .AddAssembly(typeof(FluentStorageContainer).Assembly)
            .AddAssembly(typeof(MarkdownFilePageComponent).Assembly)
            .AddAssembly(typeof(GridLayout).Assembly)
            .AddAssembly(typeof(PlainConfigurableSubject).Assembly);

        foreach (var service in _context.Services.GetServices<IHostedService>())
        {
            await service.StartAsync(CancellationToken.None);
            _startedServices.Add(service);
        }

        await _context.Services.GetRequiredService<RootManager>().RootLoaded.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => Storage.Status == StorageStatus.Connected);

        _popovers = _context.Render<MudPopoverProvider>();
        _dialogs = _context.Render<MudDialogProvider>();
        _witness = _context.Render<PathsVersionWitness>();
    }

    public IRenderedComponent<Components.Pages.Pages> OpenPage(string path)
    {
        // The page reads its path from the URL.
        _context.Services.GetRequiredService<NavigationManager>().NavigateTo($"pages/{path}");
        return _context.Render<Components.Pages.Pages>(parameters => parameters.Add(page => page.Path, path));
    }

    public string GetBrowserTitle(IRenderedComponent<Components.Pages.Pages> page) =>
        _context.Render(page.FindComponent<PageTitle>().Instance.ChildContent!).Markup;

    /// <summary>Writes a file as another program does, and lets the storage notice it.</summary>
    public async Task WriteFileAsync(string name, string content)
    {
        await File.WriteAllTextAsync(GetFilePath(name), content);
        await Storage.ReconcileAsync(new HashSet<string> { name });
    }

    /// <summary>Deletes a file as another program does, and lets the storage notice it.</summary>
    public async Task DeleteFileAsync(string name)
    {
        File.Delete(GetFilePath(name));
        await Storage.ReconcileAsync();
    }

    public string GetFilePath(string name) => Path.Combine(_directory.FullName, "Files", name);

    /// <summary>Replaces, adds or, with null, removes a child of the root in one write, like a device does.</summary>
    public void SetChild(string name, IInterceptorSubject? subject)
    {
        var children = new Dictionary<string, IInterceptorSubject>(Storage.Children);
        children.Remove(name);
        if (subject is not null)
        {
            children[name] = subject;
        }

        Storage.Children = children;
    }

    /// <summary>Waits until every component has handled the last change of the paths of the graph.</summary>
    public async Task WaitUntilPathsAreRenderedAsync()
    {
        var resolver = _context.Services.GetRequiredService<SubjectPathResolver>();
        await AsyncTestHelpers.WaitUntilAsync(() => _witness!.Instance.RenderedVersion == resolver.PathsVersion);

        // The witness renders with every other component that reads the version, so what their renders did is done after this.
        await _witness!.InvokeAsync(() => { });
    }

    /// <summary>
    /// Renders a component beside the page, as any change that the browser tab shows does. Such a render lets the render
    /// tracking release the subjects of components that are gone.
    /// </summary>
    public void RenderAnotherComponent() => _witness!.Render();

    // Not inlined, so that no local of the test keeps the subject.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public WeakReference GetWeakReference(string name) => new(Storage.Children[name]);

    /// <summary>Selects a mode in the page menu, such as Split or Source.</summary>
    public async Task SelectEditModeAsync(IRenderedComponent<Components.Pages.Pages> page, string mode)
    {
        await page.Find("[data-testid=edit-mode-menu] button").ClickAsync();
        _popovers!.WaitForElement(".mud-menu-item", TestTimeouts.Default);
        await _popovers!.FindAll(".mud-menu-item").Single(item => item.TextContent.Trim() == mode).ClickAsync();
    }

    /// <summary>Opens the text editor of the page, which gives the text when the page asks for it.</summary>
    public async Task OpenEditorAsync(IRenderedComponent<Components.Pages.Pages> page, string text)
    {
        _editorText.SetResult(text);
        await SelectEditModeAsync(page, "Source");
        page.WaitForElement("textarea", TestTimeouts.Default);
        page.WaitForAssertion(() => Assert.False(page.Find("[data-testid=save-button] button").HasAttribute("disabled")), TestTimeouts.Default);
    }

    /// <summary>Replaces the text of the open text editor without saving it.</summary>
    public async Task TypeTextAsync(IRenderedComponent<Components.Pages.Pages> page, string text)
    {
        _editorText.SetResult(text);
        await page.Find("textarea").InputAsync(text);
    }

    /// <summary>Holds every access to the files until the returned source is completed.</summary>
    public TaskCompletionSource HoldStorage()
    {
        var isFree = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Storage.Connection.Worker.RunAsync(_ => isFree.Task, CancellationToken.None);
        return isFree;
    }

    /// <summary>Lets the text editor wait with every text that the page sets until the returned handler gets its result.</summary>
    public JSRuntimeInvocationHandler HoldSetText() => _editorModule.SetupVoid("setTextAreaText", _ => true);

    public Task ClickSaveAsync(IRenderedComponent<Components.Pages.Pages> page) =>
        page.Find("[data-testid=save-button] button").ClickAsync();

    /// <summary>Gets the messages that are shown in the corner of the window.</summary>
    public IReadOnlyList<string> GetMessages() =>
        [.. _context.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message?.ToString() ?? "")];

    /// <summary>Clicks the button of the open dialog that starts with the text, once it is enabled.</summary>
    public async Task ClickDialogButtonAsync(string text)
    {
        AngleSharp.Dom.IElement FindButton() =>
            _dialogs!.FindAll(".mud-dialog button:not([disabled])").First(button => button.TextContent.Trim().StartsWith(text, StringComparison.Ordinal));

        _dialogs!.WaitForAssertion(() => FindButton(), TestTimeouts.Default);
        await FindButton().ClickAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _context.DisposeComponentsAsync();
        foreach (var service in _startedServices)
        {
            await service.StopAsync(CancellationToken.None);
        }

        await _context.DisposeAsync();
        _directory.Delete(recursive: true);
    }

    private sealed class PathsVersionWitness : ComponentBase
    {
        private long _renderedVersion;

        [Inject]
        public SubjectPathResolver Resolver { get; set; } = null!;

        public long RenderedVersion => Volatile.Read(ref _renderedVersion);

        protected override void BuildRenderTree(RenderTreeBuilder builder) => Volatile.Write(ref _renderedVersion, Resolver.PathsVersion);
    }
}
