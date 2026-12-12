using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.FritzBox.HomeBlaze;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Components;

public sealed class FritzBoxEditComponentTests : HostSecretEditComponentTestBase<FritzBox, FritzBoxEditComponent>
{
    public FritzBoxEditComponentTests()
        : base(static password => new FritzBox(NullLogger<FritzBox>.Instance) { HostAddress = HostAddress, Password = password },
            static router => router.Password)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void WhenClientsAreHidden_ThenTheEditComponentDoesNotCountThem()
    {
        // Arrange
        var router = CreateSubject("stored-secret");
        router.Clients = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal)
        {
            ["present"] = new(router, "02:00:00:00:01:01") { IsPresent = true },
            ["absent"] = new(router, "02:00:00:00:01:02") { IsPresent = false },
            ["unreadable"] = new(router, "02:00:00:00:01:03") { IsPresent = true },
            ["hidden"] = new(router, "02:00:00:00:01:04") { IsPresent = true }
        };
        Permissions.NotVisible.Add(router.Clients["hidden"]);
        Permissions.CannotRead.Add(Member(router.Clients["unreadable"], nameof(FritzBoxClient.IsPresent)));

        // Act
        var rendered = RenderForm(router);

        // Assert
        Assert.Contains("Clients: 1 present of 3", rendered.Markup, StringComparison.Ordinal);
    }
}
