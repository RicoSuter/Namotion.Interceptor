using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.HomeBlaze;
using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Widgets;

public sealed class WallboxChargerEditComponentTests : WidgetAccessTestBase
{
    [Fact]
    public async Task WhenOnlySpacesAreTypedIntoThePassword_ThenSavingKeepsTheStoredOne()
    {
        // Arrange
        var charger = new WallboxCharger(new TestHttpClientFactory(), NullLogger<WallboxCharger>.Instance)
        {
            Email = "owner@example.com",
            Password = "stored-secret",
            SerialNumber = "12345"
        };
        var rendered = Render<WallboxChargerEditComponent>(parameters => parameters.Add(component => component.Subject, charger));

        // Act
        rendered.Find("input[type=password]").Input("   ");
        var isDirty = rendered.Instance.IsDirty;
        await rendered.InvokeAsync(() => rendered.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isDirty);
        Assert.Equal("stored-secret", charger.Password);
    }
}
