using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using Namotion.Devices.Hyundai.Client;
using Namotion.Devices.Hyundai.HomeBlaze;
using Namotion.Devices.Hyundai.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace Namotion.Devices.Hyundai.Tests.Widgets;

/// <summary>
/// The widgets of a vehicle and of an account show only the values and the subjects the viewer may read.
/// </summary>
public sealed class BluelinkWidgetAccessTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();

    public BluelinkWidgetAccessTests()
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

    private static BluelinkVehicle CreateVehicle(string vin = "TESTVIN0000000001")
    {
        var vehicle = new BluelinkVehicle(
            new FakeVehicleCommands(),
            new BluelinkVehicleInfo("VEHICLE-1", vin, "Blue Car", "KONA", "EV", BluelinkProtocol.Legacy));
        vehicle.Charge.BatteryLevel = 0.8m;
        vehicle.Charge.Range = 321m;
        vehicle.Climate.IsClimateOn = true;
        vehicle.AuxiliaryBatteryLevel = 0.75m;
        return vehicle;
    }

    private static RegisteredSubjectProperty Member(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;

    [Fact]
    public void WhenTheChargeAndClimateOfTheVehicleAreHidden_ThenTheWidgetShowsNoneOfTheirValues()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        var shownMarkup = Render<BluelinkVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle)).Markup;
        _permissions.CannotShow.Add(vehicle.Charge);
        _permissions.CannotShow.Add(vehicle.Climate);

        // Act
        var rendered = Render<BluelinkVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));

        // Assert
        Assert.Contains("80%", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Climate on", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("80%", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Climate on", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("No data yet", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("12 V 75%", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenValuesOfTheVehicleAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        _permissions.CannotRead.Add(Member(vehicle, nameof(BluelinkVehicle.Title)));
        _permissions.CannotRead.Add(Member(vehicle, nameof(BluelinkVehicle.AuxiliaryBatteryLevel)));
        _permissions.CannotRead.Add(Member(vehicle.Charge, nameof(BluelinkChargeState.Range)));

        // Act
        var rendered = Render<BluelinkVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));

        // Assert
        Assert.DoesNotContain("Blue Car", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("12 V", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("321 km", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("80%", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenVehiclesAndValuesOfTheAccountAreHidden_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        using var account = Attach(new BluelinkAccount(new FakeTimeProvider(), NullLoggerFactory.Instance));
        var hidden = CreateVehicle("TESTVIN0000000002");
        account.Vehicles = new Dictionary<string, BluelinkVehicle> { ["TESTVIN0000000001"] = CreateVehicle(), ["TESTVIN0000000002"] = hidden };
        account.StatusMessage = "Paused after the request limit";
        var shownMarkup = Render<BluelinkAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account)).Markup;
        _permissions.CannotShow.Add(hidden);
        _permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.StatusMessage)));
        _permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.RequestsToday)));

        // Act
        var rendered = Render<BluelinkAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account));

        // Assert
        Assert.Contains("2 vehicle(s), 0 of", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Paused after the request limit", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("1 vehicle(s)", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("requests today", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Paused after the request limit", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheWidgetIsDisposed_ThenItNoLongerListensForChanges()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        Render<BluelinkVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle));
        Assert.Equal(1, _permissions.ChangedSubscriberCount);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(0, _permissions.ChangedSubscriberCount);
    }
}
