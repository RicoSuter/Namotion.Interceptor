namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>Reads from a camera what a user would otherwise have to enter.</summary>
public static class RtspCameraSetup
{
    private static readonly TimeSpan ReadingTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Reads the addresses of the streams over ONVIF. Only the given host is contacted, and the addresses always name it. The
    /// password is only sent as a digest. Throws <see cref="CameraException"/> with a message for the user when the camera
    /// does not answer, takes longer than 30 seconds, refuses the login or offers no stream in H.264.
    /// </summary>
    /// <param name="hostAddress">The IP address or host name of the camera, an IPv6 address in brackets.</param>
    /// <param name="onvifPort">The port of ONVIF, from 1 to 65535.</param>
    /// <param name="username">Null or empty for a camera without a login.</param>
    /// <param name="password">The password of the user, or null.</param>
    /// <param name="cancellationToken">Ends the reading with an <see cref="OperationCanceledException"/>.</param>
    public static Task<RtspCameraStreams> ReadStreamsAsync(
        string hostAddress, int onvifPort, string? username, string? password, CancellationToken cancellationToken) =>
        ReadStreamsAsync(hostAddress, onvifPort, username, password, TimeProvider.System, cancellationToken);

    internal static async Task<RtspCameraStreams> ReadStreamsAsync(
        string hostAddress, int onvifPort, string? username, string? password, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var deviceAddress = new UriBuilder("http", hostAddress, onvifPort, "/onvif/device_service").Uri;
        using var httpClient = OnvifClient.CreateHttpClient();
        var client = new OnvifClient(httpClient, deviceAddress, username, password, timeProvider);
        var profiles = await ReadProfilesAsync(client, timeProvider, cancellationToken).ConfigureAwait(false);

        var streams = profiles.Where(profile => profile.IsH264).ToArray();
        if (streams.MaxBy(stream => stream.PixelCount) is not { } full)
        {
            throw client.CreateException(profiles.Any(profile => profile.IsH265)
                ? "offers its video only in H.265. Only H.264 is supported: change the video format in the app of the camera."
                : "names no stream in H.264.");
        }

        // A camera with several lenses, or a recorder, offers streams that show something else.
        var low = streams
            .Where(stream => stream.StreamUrl != full.StreamUrl && stream.VideoSource == full.VideoSource)
            .MinBy(stream => stream.PixelCount);
        return new RtspCameraStreams(full.StreamUrl!.AbsoluteUri, low?.StreamUrl!.AbsoluteUri);
    }

    private static async Task<OnvifMediaProfile[]> ReadProfilesAsync(OnvifClient client, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(ReadingTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await client.GetMediaProfilesAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw client.CreateException($"took longer than {ReadingTimeout.TotalSeconds:0} seconds to answer.", exception);
        }
    }
}
