using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Installation.Tests;

public class HomeBlazeInstallationShutdownTests
{
    private static HomeBlazeInstallation Create(Action? stopApplication) =>
        new(
            HomeBlazeInstallationTests.CreateBuild(),
            "Production",
            () => new HttpClient(),
            new DeveloperModeService(),
            new ClientCircuitService(TimeProvider.System, NullLogger<ClientCircuitService>.Instance),
            TimeProvider.System,
            NullLogger.Instance,
            requestTimeout: null,
            stopApplication);

    [Fact]
    public void WhenRunningInAContainer_ThenShutDownStopsTheApplication()
    {
        // Arrange
        var stopCount = 0;
        var installation = Create(() => stopCount++);

        // Act
        installation.ShutDown();

        // Assert
        Assert.True(installation.ShutDown_IsEnabled);
        Assert.Equal(1, stopCount);
    }

    [Fact]
    public void WhenNotRunningInAContainer_ThenShutDownThrowsAndIsDisabled()
    {
        // Arrange
        var installation = Create(stopApplication: null);

        // Act & Assert
        Assert.False(installation.ShutDown_IsEnabled);
        var exception = Assert.Throws<InvalidOperationException>(installation.ShutDown);
        Assert.Equal("HomeBlaze can only be shut down from the UI in a container, where the restart policy starts it again.", exception.Message);
    }

    [Fact]
    public void WhenShuttingDown_ThenTheOperationRequiresConfirmation()
    {
        // Act
        var attribute = (OperationAttribute?)Attribute.GetCustomAttribute(
            typeof(HomeBlazeInstallation).GetMethod(nameof(HomeBlazeInstallation.ShutDown))!, typeof(OperationAttribute));

        // Assert
        Assert.NotNull(attribute);
        Assert.True(attribute.RequiresConfirmation);
        Assert.Equal("Shut down", attribute.Title);
    }
}
