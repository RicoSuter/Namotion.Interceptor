using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Namotion.Devices.Wallbox.Model;
using Namotion.Devices.Wallbox.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Commands;

/// <summary>
/// Reads the enabled state of the operations of a charger as the property panel and the page widgets do: from the
/// attribute of the property that the operation is registered as.
/// </summary>
public class WallboxChargerOperationEnabledTests
{
    [Fact]
    public void WhenChargerIsDisconnected_ThenItsLockAndChargingOperationsAreDisabled()
    {
        // Arrange
        var charger = CreateRegisteredCharger();
        charger.PostStatus(new ChargerStatusResponse { StatusId = 194, ConfigData = new ChargerConfiguration { Locked = 0 } });
        string[] operations = ["Lock", "Unlock", "PauseCharging", "ResumeCharging"];

        // Act
        charger.PostStatus(new ChargerStatusResponse { StatusId = 0 });

        // Assert
        var registered = charger.TryGetRegisteredSubject()!;
        Assert.All(operations, operation => Assert.False(registered.TryGetProperty(operation)!.IsMethodEnabled(), operation));
    }

    [Fact]
    public void WhenConnectedAndUnlocked_ThenLockIsEnabledAndUnlockIsDisabled()
    {
        // Arrange
        var charger = CreateRegisteredCharger();

        // Act
        charger.PostStatus(new ChargerStatusResponse { StatusId = 194, ConfigData = new ChargerConfiguration { Locked = 0 } });

        // Assert
        var registered = charger.TryGetRegisteredSubject()!;
        Assert.True(registered.TryGetProperty("Lock")!.IsMethodEnabled());
        Assert.False(registered.TryGetProperty("Unlock")!.IsMethodEnabled());
    }

    [Theory]
    [InlineData("PauseCharging", "Pause Charging", "Pause", new StateUnit[0])]
    [InlineData("ResumeCharging", "Resume Charging", "PlayArrow", new StateUnit[0])]
    [InlineData("SetChargingCurrentLimit", "Set Charging Current Limit", null, new[] { StateUnit.Ampere })]
    public void WhenAChargingOperationIsRegistered_ThenItHasTheTitleIconAndUnitsOfItsInterface(
        string operation, string expectedTitle, string? expectedIcon, StateUnit[] expectedUnits)
    {
        // Arrange
        var charger = CreateRegisteredCharger();

        // Act
        var metadata = charger.TryGetRegisteredSubject()!.TryGetProperty(operation)?.TryGetMethodMetadata();

        // Assert
        Assert.NotNull(metadata);
        Assert.Equal((expectedTitle, expectedIcon, "Charging"), (metadata.Title, metadata.Icon, metadata.Category));
        Assert.Equal(
            expectedUnits.Cast<StateUnit?>(),
            metadata.Parameters.Where(parameter => !parameter.IsRuntimeProvided).Select(parameter => parameter.Unit));
    }

    private static WallboxCharger CreateRegisteredCharger()
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(
                () => new MethodPropertyInitializer(),
                handler => handler is MethodPropertyInitializer);

        var charger = TestCharger.CreateWithoutCloud();
        ((IInterceptorSubject)charger).Context.AddFallbackContext(context);
        return charger;
    }
}
