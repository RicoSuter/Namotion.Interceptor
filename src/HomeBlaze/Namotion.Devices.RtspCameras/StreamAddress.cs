using System.Diagnostics.CodeAnalysis;

namespace Namotion.Devices.RtspCameras;

/// <summary>Checks the address of a stream that a user entered.</summary>
public static class StreamAddress
{
    /// <summary>
    /// Accepts an <c>rtsp://</c> address with a host and without a login. Without a port, a camera is reached at port 554.
    /// An @ always counts as a login, so an address that needs one contains %40 instead. A # is refused too, because it would
    /// end the address, so %23 stands for it.
    /// </summary>
    /// <param name="input">The entered text. Spaces around it are ignored.</param>
    /// <param name="url">The address, or null when the text is not valid.</param>
    /// <param name="error">What to enter instead, for the user, or null when the text is valid. Never contains the text.</param>
    public static bool TryParse(string? input, [NotNullWhen(true)] out Uri? url, [NotNullWhen(false)] out string? error)
    {
        error = null;
        if (!Uri.TryCreate(input, UriKind.Absolute, out url) || url.Scheme != "rtsp" || url.Host.Length == 0)
        {
            error = "Enter an address such as rtsp://192.168.1.123:554/stream1.";
        }
        else if (url.Fragment.Length > 0)
        {
            error = "Write %23 instead of # in the address.";
        }

        // Anywhere, because a password with an unescaped slash moves it from the login into the path.
        if (input?.Contains('@') == true)
        {
            error = "Enter the username and password in their own fields, not in the address.";
        }

        if (error is not null)
        {
            url = null;
        }

        return error is null;
    }
}
