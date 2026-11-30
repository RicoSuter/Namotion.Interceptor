using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Tesla.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Tesla.Tests.Widgets;

/// <summary>
/// The widgets of a vehicle and of an account show only the values and the subjects the viewer may read.
/// </summary>
public sealed class TeslaWidgetAccessTests : WidgetAccessTestBase
{
    public TeslaWidgetAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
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

    [Fact]
    public void WhenTheChargeOfTheVehicleIsHidden_ThenTheWidgetShowsNoneOfItsValues()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        var shownMarkup = Render<TeslaVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle)).Markup;
        Permissions.CannotShow.Add(vehicle.Charge);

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
        Permissions.CannotRead.Add(Member(vehicle, nameof(TeslaVehicle.Title)));
        Permissions.CannotRead.Add(Member(vehicle.Charge, nameof(TeslaChargeState.Range)));
        Permissions.CannotRead.Add(Member(vehicle.Climate, nameof(TeslaClimateState.InsideTemperature)));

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
        Permissions.CannotShow.Add(hidden);
        Permissions.CannotRead.Add(Member(account, nameof(TeslaAccount.StatusMessage)));

        // Act
        var rendered = Render<TeslaAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account));

        // Assert
        Assert.Contains("2 vehicle(s)", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Polling paused", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("1 vehicle(s)", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Polling paused", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheVehiclesAndTheStatusOfTheAccountAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var account = Attach(new TeslaAccount(new FakeTimeProvider(), NullLoggerFactory.Instance, () => new HttpClient()));
        Permissions.CannotRead.Add(Member(account, nameof(TeslaAccount.Vehicles)));
        Permissions.CannotRead.Add(Member(account, nameof(TeslaAccount.Status)));

        // Act
        var rendered = Render<TeslaAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account));

        // Assert
        Assert.DoesNotContain("vehicle(s)", rendered.Markup, StringComparison.Ordinal);
        Assert.Empty(rendered.FindAll(".mud-chip"));
    }
}
