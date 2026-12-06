using Bunit;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Hyundai.Client;
using Namotion.Devices.Hyundai.HomeBlaze;
using Namotion.Devices.Hyundai.Tests.Testing;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Hyundai.Tests.Widgets;

/// <summary>
/// The widgets of a vehicle and of an account show only the values and the subjects the viewer may read.
/// </summary>
public sealed class BluelinkWidgetAccessTests : WidgetAccessTestBase
{
    public BluelinkWidgetAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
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

    [Fact]
    public void WhenTheChargeAndClimateOfTheVehicleAreHidden_ThenTheWidgetShowsNoneOfTheirValues()
    {
        // Arrange
        var vehicle = Attach(CreateVehicle());
        var shownMarkup = Render<BluelinkVehicleWidget>(parameters => parameters.Add(widget => widget.Subject, vehicle)).Markup;
        Permissions.NotVisible.Add(vehicle.Charge);
        Permissions.NotVisible.Add(vehicle.Climate);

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
        Permissions.CannotRead.Add(Member(vehicle, nameof(BluelinkVehicle.Title)));
        Permissions.CannotRead.Add(Member(vehicle, nameof(BluelinkVehicle.AuxiliaryBatteryLevel)));
        Permissions.CannotRead.Add(Member(vehicle.Charge, nameof(BluelinkChargeState.Range)));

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
        Permissions.NotVisible.Add(hidden);
        Permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.StatusMessage)));
        Permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.RequestsToday)));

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
    public void WhenTheVehiclesAndTheStatusOfTheAccountAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        using var account = Attach(new BluelinkAccount(new FakeTimeProvider(), NullLoggerFactory.Instance));
        Permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.Vehicles)));
        Permissions.CannotRead.Add(Member(account, nameof(BluelinkAccount.Status)));

        // Act
        var rendered = Render<BluelinkAccountWidget>(parameters => parameters.Add(widget => widget.Subject, account));

        // Assert
        Assert.DoesNotContain("vehicle(s)", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("requests today", rendered.Markup, StringComparison.Ordinal);
        Assert.Empty(rendered.FindAll(".mud-chip"));
    }
}
