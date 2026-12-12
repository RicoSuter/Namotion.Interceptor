using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.HomeBlaze;
using Xunit;

namespace Namotion.Devices.UniFi.Tests.Components;

public sealed class UniFiConsoleEditComponentTests : HostSecretEditComponentTestBase<UniFiConsole, UniFiConsoleEditComponent>
{
    public UniFiConsoleEditComponentTests()
        : base(static apiKey => new UniFiConsole(NullLogger<UniFiConsole>.Instance) { HostAddress = HostAddress, ApiKey = apiKey },
            static console => console.ApiKey)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void WhenDevicesAndClientsAreHidden_ThenTheEditComponentDoesNotCountThem()
    {
        // Arrange
        var console = CreateSubject("stored-key");
        console.Devices = new Dictionary<string, UniFiDevice>(StringComparer.Ordinal)
        {
            ["shown"] = new("02:00:00:00:00:01") { IsConnected = true },
            ["hidden"] = new("02:00:00:00:00:02") { IsConnected = true }
        };
        console.Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal)
        {
            ["present"] = new("02:00:00:00:01:01") { IsPresent = true },
            ["absent"] = new("02:00:00:00:01:02") { IsPresent = false },
            ["unreadable"] = new("02:00:00:00:01:03") { IsPresent = true },
            ["hidden"] = new("02:00:00:00:01:04") { IsPresent = true }
        };
        Permissions.NotVisible.Add(console.Devices["hidden"]);
        Permissions.NotVisible.Add(console.Clients["hidden"]);
        Permissions.CannotRead.Add(Member(console.Clients["unreadable"], nameof(UniFiClient.IsPresent)));

        // Act
        var rendered = RenderForm(console);

        // Assert
        Assert.Contains("Devices: 1 connected of 1", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("Clients: 1 present of 3", rendered.Markup, StringComparison.Ordinal);
    }
}
