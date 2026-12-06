using Bunit;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.FritzBox.HomeBlaze;
using Namotion.Devices.FritzBox.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Widgets;

/// <summary>
/// The switch of the guest WLAN turns it on or off only when the viewer may invoke the operation.
/// </summary>
public sealed class FritzBoxWlanWidgetAccessTests : OperationWidgetAccessTestBase
{
    private FakeFritzBox? _fake;
    private FritzBox? _router;
    private FritzBoxGuestWlan? _guest;

    private FritzBoxGuestWlan Guest => _guest!;

    // The switch turns the guest WLAN to the other state, so it runs the operation of that state.
    private string SwitchMethod => Guest.IsOn == true ? nameof(FritzBoxGuestWlan.TurnOffAsync) : nameof(FritzBoxGuestWlan.TurnOnAsync);

    public override async Task InitializeAsync()
    {
        _fake = await FakeFritzBox.StartAsync();
        _router = new FritzBox(NullLogger<FritzBox>.Instance)
        {
            HostAddress = "127.0.0.1",
            Username = _fake.Username,
            Password = _fake.Password,
            DescriptionPort = _fake.HttpPort,
            MinimumInterval = TimeSpan.FromMilliseconds(50),

            // The test switches the guest WLAN itself; a poll is not needed after the first.
            PollingInterval = TimeSpan.FromHours(1),
            RetryInterval = TimeSpan.FromMilliseconds(100)
        };

        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(
                () => new MethodPropertyInitializer(),
                handler => handler is MethodPropertyInitializer);
        ((IInterceptorSubject)_router).Context.AddFallbackContext(context);

        await _router.StartAsync(CancellationToken.None);

        // The dictionary already holds the guest WLAN while its members are still being registered, and the widget shows
        // only registered members.
        await AsyncTestHelpers.WaitUntilAsync(
            () => _router.Wlans.TryGetValue(FritzBoxWlanRoles.Guest, out var wlan) && wlan.IsOn is not null &&
                wlan.TryGetMethodMember(nameof(FritzBoxGuestWlan.TurnOnAsync)) is not null &&
                wlan.TryGetMethodMember(nameof(FritzBoxGuestWlan.TurnOffAsync)) is not null,
            message: "The router should report the state of its guest WLAN, and its operations should be registered.");
        _guest = (FritzBoxGuestWlan)_router.Wlans[FritzBoxWlanRoles.Guest];
    }

    protected override async ValueTask DisposeFixturesAsync()
    {
        if (_router is not null)
        {
            await _router.StopAsync(CancellationToken.None);
            _router.Dispose();
        }

        if (_fake is not null)
        {
            await _fake.DisposeAsync();
        }
    }

    [Fact]
    public async Task WhenTheUserMayInvokeTheSwitchOperation_ThenTheSwitchIsEnabledAndSwitchesTheGuestWlan()
    {
        // Arrange
        var wasOn = Guest.IsOn!.Value;
        var rendered = Render<FritzBoxWlanWidget>(parameters => parameters.Add(widget => widget.Subject, Guest));
        var input = FindSwitch(rendered);
        Assert.False(input.HasAttribute("disabled"), rendered.Markup);

        // Act
        await input.ChangeAsync(new() { Value = !wasOn });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _fake!.Actions.Contains("SetEnable"), message: "The router should switch the guest WLAN.");
        Assert.Equal(!wasOn, _fake!.IsGuestWlanEnabled);
        Assert.Empty(ShownMessages);
    }

    [Fact]
    public void WhenTheUserMayNotInvokeTheSwitchOperation_ThenTheSwitchIsDisabledWithTheReason()
    {
        // Arrange
        Permissions.CannotInvoke.Add(Guest.TryGetMethodMember(SwitchMethod)!);

        // Act
        var rendered = Render<FritzBoxWlanWidget>(parameters => parameters.Add(widget => widget.Subject, Guest));

        // Assert
        var input = FindSwitch(rendered);
        Assert.True(input.HasAttribute("disabled"), rendered.Markup);
        Assert.NotNull(rendered.Find($"[title='{AccessDeniedTexts.Tooltip}']"));
    }

    [Fact]
    public async Task WhenTheRolesChangeAfterTheSwitchRendered_ThenTheGuestWlanIsNotSwitchedAndTheRefusalIsShown()
    {
        // Arrange
        var wasOn = Guest.IsOn!.Value;
        var rendered = Render<FritzBoxWlanWidget>(parameters => parameters.Add(widget => widget.Subject, Guest));
        // The toggle of the switch as rendered before the change: a later render, such as one for an update the router
        // reports, disables the switch, which then ignores a change of its input.
        var toggle = rendered.FindComponent<MudSwitch<bool>>().Instance.ValueChanged;
        Permissions.CannotInvoke.Add(Guest.TryGetMethodMember(SwitchMethod)!);

        // Act
        await rendered.InvokeAsync(() => toggle.InvokeAsync(!wasOn));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => ShownMessages.Count > 0, message: "The refusal should be shown.");
        Assert.Equal("Not allowed", Assert.Single(ShownMessages).Title);
        Assert.DoesNotContain("SetEnable", _fake!.Actions);
        Assert.Equal(wasOn, _fake.IsGuestWlanEnabled);
    }

    private static AngleSharp.Dom.IElement FindSwitch(IRenderedComponent<FritzBoxWlanWidget> rendered) =>
        rendered.Find("input[type=checkbox]");
}
