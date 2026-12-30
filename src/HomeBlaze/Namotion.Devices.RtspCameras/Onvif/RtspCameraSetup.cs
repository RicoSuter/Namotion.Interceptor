namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>Reads from a camera what a user would otherwise have to enter.</summary>
public static class RtspCameraSetup
{
    /// <summary>
    /// Reads the addresses of the streams over ONVIF. Only the given host is contacted, and the addresses always name it. The
    /// password is only sent as a digest. Throws <see cref="CameraException"/> with a message for the user when the camera
    /// does not answer, refuses the login or offers no stream in H.264.
    /// </summary>
    /// <param name="hostAddress">The IP address or host name of the camera, an IPv6 address in brackets.</param>
    /// <param name="onvifPort">The port of ONVIF, from 1 to 65535.</param>
    /// <param name="username">Null or empty for a camera without a login.</param>
    /// <param name="password">The password of the user, or null.</param>
    /// <param name="cancellationToken">Ends the reading with an <see cref="OperationCanceledException"/>.</param>
    public static async Task<RtspCameraStreams> ReadStreamsAsync(
        string hostAddress, int onvifPort, string? username, string? password, CancellationToken cancellationToken)
    {
        var deviceAddress = new UriBuilder("http", hostAddress, onvifPort, "/onvif/device_service").Uri;
        using var httpClient = OnvifClient.CreateHttpClient();
        var client = new OnvifClient(httpClient, deviceAddress, username, password, TimeProvider.System);
        var profiles = await client.GetMediaProfilesAsync(cancellationToken).ConfigureAwait(false);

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
}
