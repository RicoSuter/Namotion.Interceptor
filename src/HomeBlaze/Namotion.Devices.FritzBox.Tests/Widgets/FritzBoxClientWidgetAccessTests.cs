using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Devices.FritzBox.HomeBlaze;
using Namotion.Devices.FritzBox.Parsing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Widgets;

/// <summary>
/// The widget of a client shows only the values the viewer may read.
/// </summary>
public sealed class FritzBoxClientWidgetAccessTests : BunitContext, IAsyncLifetime
{
    private const string MacAddress = "AA:BB:CC:DD:EE:01";

    private readonly TestUserPermissions _permissions = new();
    private readonly FritzBox _router = new(NullLogger<FritzBox>.Instance);
    private readonly FritzBoxClient _client;

    public FritzBoxClientWidgetAccessTests()
    {
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddSingleton<IUserPermissions>(_permissions);

        _client = new FritzBoxClient(_router, MacAddress);
        ((IInterceptorSubject)_client).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        _client.Update(new HostEntry(MacAddress, "192.168.178.20", true, "laptop", "802.11", 0, 144, false), null, null);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        _router.Dispose();
    }

    private RegisteredSubjectProperty Member(string propertyName) =>
        _client.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;

    [Fact]
    public void WhenValuesOfTheClientAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        var shownMarkup = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, _client)).Markup;
        _permissions.CannotRead.Add(Member(nameof(FritzBoxClient.Title)));
        _permissions.CannotRead.Add(Member(nameof(FritzBoxClient.IpAddress)));
        _permissions.CannotRead.Add(Member(nameof(FritzBoxClient.IsPresent)));

        // Act
        var rendered = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, _client));

        // Assert
        Assert.Contains("laptop", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("192.168.178.20", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Present", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("laptop", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("192.168.178.20", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Present", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Absent", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheRolesChange_ThenTheWidgetRendersTheNewAnswer()
    {
        // Arrange
        var rendered = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, _client));
        Assert.Contains("192.168.178.20", rendered.Markup, StringComparison.Ordinal);

        // Act
        _permissions.CannotRead.Add(Member(nameof(FritzBoxClient.IpAddress)));
        _permissions.RaiseChanged();

        // Assert
        rendered.WaitForAssertion(() => Assert.DoesNotContain("192.168.178.20", rendered.Markup, StringComparison.Ordinal));
    }
}
