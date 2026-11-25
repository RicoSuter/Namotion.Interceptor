using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using Namotion.Devices.Tesla.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace Namotion.Devices.Tesla.Tests.Widgets;

/// <summary>
/// The widgets of a vehicle and of an account show only the values and the subjects the viewer may read.
/// </summary>
public sealed class TeslaWidgetAccessTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();

    public TeslaWidgetAccessTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton<IUserPermissions>(_permissions);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    private static TSubject Attach<TSubject>(TSubject subject)
        where TSubject : IInterceptorSubject
    {
        subject.Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        return subject;
    }

    private static TeslaVehicle CreateVehicle(string vin = "TESTVIN0000000001")
    {
        var vehicle = new TeslaVehicle(1, vin, new FakeTimeProvider(), NullLogger.Instance);
        vehicle.DisplayName = "Red Car";
        vehicle.Charge.BatteryLevel = 0.8m;
        vehicle.Charge.ChargeLimit = 0.9m;
        vehicle.Charge.Range = 321m;
        vehicle.Climate.InsideTemperature = 21.5m;
        return vehicle;
    }

    private static RegisteredSubjectProperty Member(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;

    [Fact]
    public void WhenTheChargeOfTheVehicleIsHidden_ThenTheWidgetShowsNoneOfItsValues()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        var shownMarkup = Render<TeslaVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle)).Markup;
        _permissions.CannotShow.Add(vehicle.Charge);

        // Act
        var rendered = Render<TeslaVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));

        // Assert
        Assert.Contains("80%", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("80%", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("321 km", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("No data yet", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("21.5 °C", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenValuesOfTheVehicleAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        _permissions.CannotRead.Add(Member(vehicle, nameof(TeslaVehicle.Title)));
        _permissions.CannotRead.Add(Member(vehicle.Charge, nameof(TeslaChargeState.Range)));
        _permissions.CannotRead.Add(Member(vehicle.Climate, nameof(TeslaClimateState.InsideTemperature)));

        // Act
        var rendered = Render<TeslaVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));

        // Assert
        Assert.DoesNotContain("Red Car", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("321 km", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("21.5 °C", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("80%", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenVehiclesAndTheStatusMessageOfTheAccountAreHidden_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        var account = Attach(new TeslaAccount(new FakeTimeProvider(), NullLoggerFactory.Instance, () => new HttpClient()));
        var hidden = CreateVehicle("TESTVIN0000000002");
        account.Vehicles = new Dictionary<string, TeslaVehicle> { ["TESTVIN0000000001"] = CreateVehicle(), ["TESTVIN0000000002"] = hidden };
        account.StatusMessage = "Polling paused";
        var shownMarkup = Render<TeslaAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account)).Markup;
        _permissions.CannotShow.Add(hidden);
        _permissions.CannotRead.Add(Member(account, nameof(TeslaAccount.StatusMessage)));

        // Act
        var rendered = Render<TeslaAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account));

        // Assert
        Assert.Contains("2 vehicle(s)", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Polling paused", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("1 vehicle(s)", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Polling paused", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheWidgetIsDisposed_ThenItNoLongerListensForChanges()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        Render<TeslaVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));
        Assert.Equal(1, _permissions.ChangedSubscriberCount);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(0, _permissions.ChangedSubscriberCount);
    }
}
