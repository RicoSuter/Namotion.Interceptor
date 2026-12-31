using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Components.Editors;
using HomeBlaze.Components.Operations;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.ZWave;
using Namotion.Devices.ZWave.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Host.Tests;

/// <summary>
/// The edit dialog of a Z-Wave device reports a refused or failed save once, and offers to set a configuration parameter
/// only to a viewer who may run the operation.
/// </summary>
public sealed class ZWaveDeviceEditTests : WidgetAccessTestBase
{
    private readonly ServiceProvider _serializerServices = new ServiceCollection().BuildServiceProvider();
    private readonly RootManager _rootManager;
    private readonly ZWaveHub _hub;
    private readonly IRenderedComponent<MudDialogProvider> _dialogProvider;

    public ZWaveDeviceEditTests()
    {
        var context = SubjectContextFactory.Create(new ServiceCollection());
        var typeProvider = new TypeProvider();
        var pathResolver = new SubjectPathResolver(context, () => null);
        _rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, _serializerServices),
            context,
            pathResolver,
            new HomeBlaze.Services.Messaging.EventBus());
        Services.AddSingleton(_rootManager);
        Services.AddSingleton(pathResolver);
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(ZWaveDeviceEditComponent).Assembly)));
        Services.AddScoped<ISubjectEditService, SubjectEditService>();
        Services.AddScoped<ISubjectOperationService, SubjectOperationService>();

        // A stick of another network, so that the device configuration cannot be changed.
        _hub = new ZWaveHub(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance)
        {
            HomeId = 0x12345678,
            ConnectedHomeId = 0xC0FFEE01,
            DeviceConfigurations = new Dictionary<int, ZWaveDeviceConfiguration> { [20] = new() { Name = "Plug" } }
        };
        ((IInterceptorSubject)_hub).Context.AddFallbackContext(context);
        _hub.Devices = new Dictionary<int, ZWaveDevice> { [20] = new(_hub, 20) };
        _dialogProvider = Render<MudDialogProvider>();
    }

    private ZWaveDevice Device => _hub.Devices[20];

    private IEnumerable<string?> SnackbarMessages => Services.GetRequiredService<ISnackbar>().ShownSnackbars.Select(snackbar => snackbar.Message);

    [Fact]
    public async Task WhenTheSaveFails_ThenOnlyTheErrorDialogReportsIt()
    {
        // Arrange
        var panel = RenderPanel();
        await panel.Find("input[type=text]").InputAsync(new ChangeEventArgs { Value = "Other" });

        // Act
        var isSaved = await panel.InvokeAsync(() => panel.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isSaved);
        await _dialogProvider.WaitForAssertionAsync(
            () => Assert.Contains("The stick belongs to another network", _dialogProvider.FindComponent<MethodErrorDialog>().Markup), TestTimeouts.Default);
        Assert.Empty(SnackbarMessages);
        Assert.Equal("Plug", _hub.DeviceConfigurations[20].Name);
    }

    [Fact]
    public async Task WhenTheViewerMayNotRunTheEditOperation_ThenSavingShowsTheRefusalAndThrowsItAsReported()
    {
        // Arrange
        Permissions.CannotAdminister.Add(((IInterceptorSubject)Device).TryGetMethodMember(nameof(ZWaveDevice.UpdateConfigurationAsync))!);
        var component = Render<ZWaveDeviceEditComponent>(parameters => parameters.Add(editor => editor.Subject, Device));
        await component.Find("input[type=text]").InputAsync(new ChangeEventArgs { Value = "Other" });
        ISubjectEditComponent editComponent = component.Instance;

        // Act: the save waits for the refusal to be closed.
        var save = Record.ExceptionAsync(() => component.InvokeAsync(() => editComponent.SaveAsync(CancellationToken.None)));
        await _dialogProvider.WaitForAssertionAsync(
            () => Assert.Contains(AccessDeniedTexts.Invoke, _dialogProvider.Markup), TestTimeouts.Default);
        var title = _dialogProvider.Find(".mud-dialog-title").TextContent.Trim();
        await _dialogProvider.FindAll("button").Single(button => button.TextContent.Trim() == "OK").ClickAsync(new MouseEventArgs());
        var exception = await save;

        // Assert
        Assert.Equal(AccessDeniedTexts.Title, title);
        Assert.IsType<ReportedSaveFailureException>(exception);
        Assert.Empty(SnackbarMessages);
        Assert.Equal("Plug", _hub.DeviceConfigurations[20].Name);
    }

    [Fact]
    public async Task WhenTheViewerMayNotSetAConfigurationParameter_ThenTheSetButtonIsDisabledAndSaysWhy()
    {
        // Arrange
        _hub.IsConnected = true;
        Permissions.CannotInvoke.Add(((IInterceptorSubject)Device).TryGetMethodMember(nameof(ZWaveDevice.SetConfigurationParameterAsync))!);
        var panel = RenderPanel();

        // Act
        await OpenConfigurationTabAndEnterParameterAsync(panel);

        // Assert
        var setButton = panel.Find("[data-testid='zwave-device-edit-set-parameter']");
        Assert.True(setButton.HasAttribute("disabled"));
        Assert.Equal(AccessDeniedTexts.Tooltip, setButton.GetAttribute("title"));
    }

    [Fact]
    public async Task WhenSettingAConfigurationParameterFails_ThenTheErrorDialogShowsItAndNoSuccess()
    {
        // Arrange: the hub counts as connected, but no stick is.
        _hub.IsConnected = true;
        var panel = RenderPanel();
        await OpenConfigurationTabAndEnterParameterAsync(panel);
        var setButton = panel.Find("[data-testid='zwave-device-edit-set-parameter']");
        Assert.False(setButton.HasAttribute("disabled"));
        Assert.Null(setButton.GetAttribute("title"));

        // Act: the click handler waits for the confirmation.
        var click = setButton.ClickAsync(new MouseEventArgs());
        await _dialogProvider.WaitForAssertionAsync(
            () => Assert.Contains("Set parameter 5 of", _dialogProvider.Markup), TestTimeouts.Default);
        await _dialogProvider.FindAll("button").Single(button => button.TextContent.Trim() == "Set").ClickAsync(new MouseEventArgs());
        await click;

        // Assert
        await _dialogProvider.WaitForAssertionAsync(
            () => Assert.Contains("The Z-Wave stick is not connected.", _dialogProvider.FindComponent<MethodErrorDialog>().Markup), TestTimeouts.Default);
        Assert.Empty(SnackbarMessages);
    }

    private static async Task OpenConfigurationTabAndEnterParameterAsync(IRenderedComponent<SubjectEditPanel> panel)
    {
        await panel.FindAll(".mud-tab").Single(tab => tab.TextContent.Trim() == "Configuration").ClickAsync(new MouseEventArgs());
        await panel.Find("[data-testid='zwave-device-edit-configuration-tab'] input[inputmode='numeric']").InputAsync(new ChangeEventArgs { Value = "5" });
        await panel.FindAll("[data-testid='zwave-device-edit-configuration-tab'] input")[1].InputAsync(new ChangeEventArgs { Value = "1" });
    }

    protected override async ValueTask DisposeFixturesAsync()
    {
        _rootManager.Dispose();
        await _serializerServices.DisposeAsync();
    }

    private IRenderedComponent<SubjectEditPanel> RenderPanel() =>
        Render<SubjectEditPanel>(parameters => parameters.Add(panel => panel.Subject, Device));
}
