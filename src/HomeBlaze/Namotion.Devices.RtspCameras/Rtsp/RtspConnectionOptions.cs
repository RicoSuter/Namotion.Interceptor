using System.Diagnostics.CodeAnalysis;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>Where a stream is and how to log in. The text form contains only the host and the port.</summary>
internal sealed record RtspConnectionOptions(Uri Url, string? Username, string? Password, RtspAuthentication Authentication)
{
    /// <summary>The longest address or session that is sent to a camera, which chooses most of both.</summary>
    public const int MaximumEchoedLength = 2 * 1024;

    /// <summary>
    /// How long a connection may go without a complete picture, from the start of its opening. The limits of the connection
    /// itself do not notice a camera whose pictures always have missing parts.
    /// </summary>
    public static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(15);

    private const int DefaultPort = 554;

    public int Port => Url.Port > 0 ? Url.Port : DefaultPort;

    /// <summary>Returns false with a message for the user when the address is not valid, see <see cref="StreamAddress"/>.</summary>
    public static bool TryCreate(
        string? streamUrl, string? username, string? password, RtspAuthentication authentication,
        [NotNullWhen(true)] out RtspConnectionOptions? options, [NotNullWhen(false)] out string? error)
    {
        options = StreamAddress.TryParse(streamUrl, out var url, out error) ? new RtspConnectionOptions(url, username, password, authentication) : null;
        return options is not null;
    }

    public override string ToString() => $"{Url.Host}:{Port}";

    /// <summary>A failure with a message for the user: the camera, followed by the problem as the rest of the sentence.</summary>
    public CameraException CreateException(string problem, Exception? innerException = null) =>
        new($"The camera at {this} {problem}", innerException);

    public CameraException CreateLoginRefusedException() => new($"The camera at {this} refused the login.") { IsLoginRefused = true };

    /// <summary>The failure of a connection that exceeded the <see cref="PictureTimeout"/>.</summary>
    public CameraException CreatePictureTimeoutException(Exception innerException) =>
        CreateException($"sent no complete picture within {PictureTimeout.TotalSeconds:0} seconds.", innerException);
}
