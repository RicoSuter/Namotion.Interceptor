using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Site;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Lifecycle;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>
/// Renders the parts of the page for an energy manager at <c>/Energy</c> with the load <c>Left</c>, whose charger at <c>/Charger</c> has the title
/// "Charger left". Nothing calculates results: the tests set the state that the simulation publishes. Times and money are formatted for en-US, in UTC.
/// </summary>
internal sealed class EnergyPageTestHost : IAsyncDisposable
{
    private readonly CultureScope _culture = new();
    private readonly BunitContext _bunit = new();
    private readonly TestRoot _root;
    private readonly SubjectPathResolver _resolver;

    public EnergyPageTestHost(SimulationComparison? results = null)
    {
        Time = new FakeTimeProvider(TestResults.Now.AddMinutes(3));
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithReadPropertyRecorder().WithRegistry().WithParents()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);
        _root = new TestRoot(context);
        _resolver = new SubjectPathResolver(context, () => _root);
        context.AddService(_resolver);

        _bunit.JSInterop.Mode = JSRuntimeMode.Loose;
        _bunit.Services.AddMudServices();
        _bunit.Services.AddBlazorSubjectTracking();
        _bunit.Services.AddSingleton<TimeProvider>(Time);
        _bunit.Services.AddSingleton(_resolver);
        _bunit.Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(EnergyManagerPage).Assembly)));
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);
        _bunit.Services.AddSingleton<ITimeZoneDisplay>(timeZone);
        _bunit.Services.GetRequiredService<IDialogService>().DialogInstanceAddedAsync += _ =>
        {
            OpenedDialogCount++;
            return Task.CompletedTask;
        };
        _bunit.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        Add("Grid", new TestMeter());
        (Charger.LastUpdated, Charger.IsPluggedIn) = (Time.GetUtcNow(), true);
        Add("Charger", Charger);
        Manager = AddManager("Energy", results);
    }

    public FakeTimeProvider Time { get; }

    public TestCharger Charger { get; } = new() { Title = "Charger left", ChargingPhases = 3 };

    public EnergyManager Manager { get; }

    public ChargerLoad Load => (ChargerLoad)Manager.Loads["Left"];

    /// <summary>Adds an energy manager that has calculated the results, or nothing yet.</summary>
    public EnergyManager AddManager(string name, SimulationComparison? results)
    {
        var manager = new EnergyManager(_resolver, Time, applicationLifetime: null, NullLogger<EnergyManager>.Instance)
        {
            Title = name,
            Status = HomeBlaze.Abstractions.ServiceStatus.Running,
            Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = "/Grid/MeasuredPower" }] },
            Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Left"] = new ChargerLoad { ChargerPath = "/Charger" } },
            Tariff = new TariffConfiguration { ImportPrice = 0.30m, ExportPrice = 0.08m }
        };
        Add(name, manager);
        if (results is not null)
        {
            Publish(manager, results);
        }

        return manager;
    }

    /// <summary>Publishes results as the simulation does.</summary>
    public static void Publish(EnergyManager manager, SimulationComparison results)
    {
        manager.Comparison = results;
        manager.SimulatedFrom = results.From;
        manager.SimulatedUntil = results.To;
        manager.CoveredShare = results.CoveredShare;
        manager.Progress = 1m;
    }

    /// <summary>Sets what the simulation would do with the charger now.</summary>
    public void Decide(LoadReasonKind reason, decimal power = 0m, DateTimeOffset? until = null)
    {
        Load.SimulatedPower = power;
        Load.SimulatedReason = reason;
        Load.SimulatedReasonUntil = until;
    }

    /// <summary>The storage of the configurations.</summary>
    public TestRoot Storage => _root;

    /// <summary>Renders the dialogs that are opened after this.</summary>
    public IRenderedComponent<MudDialogProvider> RenderDialogs() => _bunit.Render<MudDialogProvider>();

    /// <summary>The number of dialogs that were opened. They are not rendered, because they need more of the host than there is here.</summary>
    public int OpenedDialogCount { get; private set; }

    /// <summary>The messages that were shown at the edge of the screen.</summary>
    public IEnumerable<string?> Messages => _bunit.Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(message => message.Message);

    /// <summary>Checks that the page has moved the focus once, and gets to which element.</summary>
    public ElementReference GetFocused() => (ElementReference)_bunit.JSInterop.VerifyFocusAsyncInvoke().Arguments[0]!;

    /// <summary>The address of the page.</summary>
    public NavigationManager Navigation => _bunit.Services.GetRequiredService<NavigationManager>();

    /// <param name="tab">The tab in the address, or null for an address without one.</param>
    public IRenderedComponent<EnergyManagerPage> RenderPage(string? tab = null)
    {
        Navigation.NavigateTo(tab is null ? "pages/Energy" : $"pages/Energy?tab={tab}");
        return _bunit.Render<EnergyManagerPage>(parameters => parameters.Add(page => page.Subject, Manager));
    }

    public IRenderedComponent<EnergyManagerWidget> RenderWidget() =>
        _bunit.Render<EnergyManagerWidget>(parameters => parameters.Add(widget => widget.Subject, Manager));

    public async ValueTask DisposeAsync()
    {
        await _bunit.DisposeAsync();
        _culture.Dispose();
    }

    /// <summary>Attaches a subject under <c>/name</c>.</summary>
    public void Add(string name, IInterceptorSubject subject) =>
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { [name] = subject };
}
