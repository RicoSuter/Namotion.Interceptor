using Bunit;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Operations;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.Sonos.HomeBlaze;
using Namotion.Devices.Sonos.Tests.Testing;
using Namotion.Interceptor.Registry;
using Xunit;

namespace Namotion.Devices.Sonos.Tests.Widgets;

/// <summary>
/// The widgets show only the values the viewer may read, also in their controls, icons and texts.
/// </summary>
public sealed class SonosWidgetReadAccessTests : WidgetAccessTestBase
{
    private readonly SonosSystem _system;
    private readonly SonosPlayer _player;
    private readonly SonosGroup _group;

    public SonosWidgetReadAccessTests()
    {
        Services.AddScoped<ISubjectOperationService, SubjectOperationService>();

        _system = Attach(new SonosSystem(new TestHttpClientFactory(), NullLogger<SonosSystem>.Instance));
        _player = new SonosPlayer(_system, "RINCON_A00000000000001400")
        {
            RoomName = "Kitchen",
            Volume = 0.3m,
            IsMuted = true,
            ReportedTrackTitle = "Secret Song"
        };
        _system.Players = new Dictionary<string, SonosPlayer> { [_player.Uuid] = _player };
        _player.HomeTheater = new SonosHomeTheater(_player) { NightMode = true, SpeechEnhancement = true };
        _group = new SonosGroup(_system, _player) { Volume = 0.3m };
        _system.Groups = new Dictionary<string, SonosGroup> { ["group"] = _group };
    }

    [Fact]
    public void WhenTheValuesOfControlsAreNotReadable_ThenTheWidgetOfThePlayerLeavesTheControlsOut()
    {
        // Arrange
        string[] controls = ["sonos-volume", "sonos-mute", "sonos-night-mode"];
        var shown = RenderPlayer();
        var shownControls = controls.Count(testId => shown.FindAll($"[data-testid={testId}]").Count > 0);
        Permissions.CannotRead.Add(Member(_player, nameof(SonosPlayer.Volume)));
        Permissions.CannotRead.Add(Member(_player, nameof(SonosPlayer.IsMuted)));
        Permissions.CannotRead.Add(Member(_player.HomeTheater!, nameof(SonosHomeTheater.NightMode)));

        // Act
        var rendered = RenderPlayer();

        // Assert
        Assert.Equal(controls.Length, shownControls);
        Assert.All(controls, testId => Assert.Empty(rendered.FindAll($"[data-testid={testId}]")));
        Assert.Single(rendered.FindAll("[data-testid=sonos-speech-enhancement]"));
        Assert.Single(rendered.FindAll("[data-testid=sonos-next]"));
    }

    [Fact]
    public void WhenThePlaybackIsNotReadable_ThenNeitherTheButtonNorTheTextTellsIt()
    {
        // Arrange
        _player.ReportedTrackTitle = null;
        var shown = RenderPlayer();
        var shownIcon = GetTogglePlaybackIcon(shown);
        var shownText = shown.Find(".mud-paper").TextContent;
        Permissions.CannotRead.Add(Member(_player, nameof(SonosPlayer.IsPlaying)));

        // Act
        var rendered = RenderPlayer();

        // Assert
        Assert.Equal(Icons.Material.Filled.PlayArrow, shownIcon);
        Assert.Contains("Nothing playing", shownText, StringComparison.Ordinal);
        Assert.Equal(Icons.Material.Filled.NotStarted, GetTogglePlaybackIcon(rendered));
        Assert.DoesNotContain("playing", rendered.Find(".mud-paper").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenTheTrackTitleIsNotReadable_ThenTheWidgetOfThePlayerDoesNotShowIt()
    {
        // Arrange
        var shownMarkup = RenderPlayer().Markup;
        Permissions.CannotRead.Add(Member(_player, nameof(SonosPlayer.CurrentTrackTitle)));

        // Act
        var rendered = RenderPlayer();

        // Assert
        Assert.Contains("Secret Song", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret Song", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheRoomNameAndTheVolumeAreNotReadable_ThenTheWidgetOfTheGroupDoesNotShowThem()
    {
        // Arrange
        var shown = Render<SonosGroupWidget>(parameters => parameters.Add(widget => widget.Subject, _group));
        var shownMarkup = shown.Markup;
        Permissions.CannotRead.Add(Member(_player, nameof(SonosPlayer.RoomName)));
        Permissions.CannotRead.Add(Member(_group, nameof(SonosGroup.Volume)));

        // Act
        var rendered = Render<SonosGroupWidget>(parameters => parameters.Add(widget => widget.Subject, _group));

        // Assert
        Assert.Contains("Kitchen", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("sonos-volume", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Kitchen", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("sonos-volume", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheGroupsAndTheConnectionAreNotReadable_ThenTheWidgetOfTheSystemLeavesThemOut()
    {
        // Arrange
        Permissions.CannotRead.Add(Member(_system, nameof(SonosSystem.Groups)));
        Permissions.CannotRead.Add(Member(_system, nameof(SonosSystem.IsConnected)));

        // Act
        var rendered = Render<SonosSystemWidget>(parameters => parameters.Add(widget => widget.Subject, _system));

        // Assert
        Assert.Equal("1", Assert.Single(rendered.FindAll(".mud-typography-h5")).TextContent.Trim());
        Assert.Contains("Kitchen", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
    }

    private IRenderedComponent<SonosPlayerWidget> RenderPlayer() =>
        Render<SonosPlayerWidget>(parameters => parameters.Add(widget => widget.Subject, _player));

    private static string? GetTogglePlaybackIcon(IRenderedComponent<SonosPlayerWidget> rendered) =>
        rendered.FindComponents<MudIconButton>()
            .Single(button => Equals(button.Instance.UserAttributes["data-testid"], "sonos-toggle-playback"))
            .Instance.Icon;
}
