using HomeBlaze.Cameras.Abstractions;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>How to move what a stream of a camera shows.</summary>
/// <param name="Profile">What is sent to move the camera, or null when nothing can move.</param>
/// <param name="Capabilities">What can move.</param>
/// <param name="CanPanAndTiltToPosition">Whether pan and tilt can move to a position.</param>
/// <param name="CanZoomToPosition">Whether zoom can move to a position.</param>
internal sealed record OnvifMovementTarget(
    (OnvifClient Client, Uri Address, string Token)? Profile, CameraMovementCapabilities Capabilities,
    bool CanPanAndTiltToPosition, bool CanZoomToPosition)
{
    public static readonly OnvifMovementTarget Nothing = new(null, new CameraMovementCapabilities(), false, false);

    /// <summary>Asks the camera. Nothing can move when it offers no movement for the video of the stream.</summary>
    /// <param name="client">Asks the camera of the stream.</param>
    /// <param name="stream">The stream, whose address tells what to move on a camera with several video sources.</param>
    /// <param name="cancellationToken">Ends the reading with an <see cref="OperationCanceledException"/>.</param>
    public static async Task<OnvifMovementTarget> ReadAsync(OnvifClient client, RtspConnectionOptions stream, CancellationToken cancellationToken)
    {
        var (mediaAddress, movementAddress) = await client.GetServiceAddressesAsync(cancellationToken).ConfigureAwait(false);
        return movementAddress is not null &&
            await FindProfileAsync(client, stream, mediaAddress, cancellationToken).ConfigureAwait(false) is { Movement: { } capabilities } profile
            ? new OnvifMovementTarget((client, movementAddress, profile.Token), capabilities, profile.CanPanAndTiltToPosition, profile.CanZoomToPosition)
            : Nothing;
    }

    /// <summary>Returns the first profile that moves what the stream shows, or null when none does.</summary>
    private static async Task<OnvifMediaProfile?> FindProfileAsync(
        OnvifClient client, RtspConnectionOptions stream, Uri mediaAddress, CancellationToken cancellationToken)
    {
        var profiles = await client.GetProfilesAsync(mediaAddress, cancellationToken).ConfigureAwait(false);
        var movable = profiles.Where(profile => profile.Movement is not null).ToArray();
        if (movable.Length == 0 || profiles.Select(profile => profile.VideoSource).OfType<string>().Distinct().Count() < 2)
        {
            return movable.FirstOrDefault();
        }

        // A camera with several lenses, or a recorder, where another profile could move something else. Without a video source,
        // it is not known which other profile shows the same.
        var shown = await FindShownProfileAsync(client, stream, mediaAddress, profiles, cancellationToken).ConfigureAwait(false);
        return shown.Movement is not null || string.IsNullOrEmpty(shown.VideoSource)
            ? shown
            : movable.FirstOrDefault(profile => profile.VideoSource == shown.VideoSource);
    }

    private static async Task<OnvifMediaProfile> FindShownProfileAsync(
        OnvifClient client, RtspConnectionOptions stream, Uri mediaAddress, OnvifMediaProfile[] profiles, CancellationToken cancellationToken)
    {
        CameraException? firstFailure = null;
        foreach (var profile in profiles.Where(profile => profile.IsH264))
        {
            try
            {
                if (IsShown(stream, await client.GetStreamUrlAsync(mediaAddress, profile.Token, cancellationToken).ConfigureAwait(false)))
                {
                    return profile;
                }
            }
            catch (CameraException exception) when (!exception.IsLoginRefused)
            {
                // For example an offline channel of a recorder, which does not matter when another one is shown.
                firstFailure ??= exception;
            }
        }

        throw firstFailure as Exception ?? new InvalidOperationException(client.GetMessage(
            "has several video sources and does not name the configured stream address, so it is not known what to move."));
    }

    private static bool IsShown(RtspConnectionOptions stream, Uri streamUrl) =>
        (stream with { Url = streamUrl }).Port == stream.Port && streamUrl.PathAndQuery == stream.Url.PathAndQuery;
}
