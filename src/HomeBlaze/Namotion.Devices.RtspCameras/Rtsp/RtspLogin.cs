using System.Net;
using System.Text.RegularExpressions;
using Rtsp;
using Rtsp.Messages;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>Adds the login to requests, once the camera asked for one.</summary>
internal sealed partial class RtspLogin(RtspConnectionOptions options)
{
    private const int MaximumChallengeLength = 4 * 1024; // SharpRTSP needs quadratic time to parse it

    private Authentication? _authentication;
    private uint _nonceCount;
    private string _opaque = "";

    /// <summary>
    /// Takes over what the camera offers in its answer. Throws when there is no login, or when the camera offers nothing
    /// that the settings allow.
    /// </summary>
    public void Accept(RtspResponse answer)
    {
        if (string.IsNullOrEmpty(options.Username) || !answer.Headers.TryGetValue("WWW-Authenticate", out var challenge) || challenge is null)
        {
            throw options.CreateException("refused the login.");
        }

        if (challenge.Length > MaximumChallengeLength)
        {
            throw options.CreateException("sent data that cannot be read.");
        }

        // Prefers digest over basic.
        var authentication = Authentication.Create(new NetworkCredential(options.Username, options.Password), challenge);
        if (authentication is not AuthenticationDigest && options.Authentication != RtspAuthentication.Basic)
        {
            throw options.CreateException("offers only basic authentication. To allow it, set Authentication of the camera in HomeBlaze to Basic. The password is then sent in readable form.");
        }

        _authentication = authentication;
        _nonceCount = 0;
        _opaque = OpaqueRegex().Match(challenge).Value;
    }

    public void Authorize(RtspRequest request, string method, string url)
    {
        if (_authentication is null)
        {
            return;
        }

        var authorization = _authentication.GetResponse(++_nonceCount, url, method, []);
        if (_authentication is AuthenticationDigest)
        {
            // SharpRTSP leaves out both. A camera takes the hash for MD5 without the name of the algorithm.
            authorization += Sha256ResponseRegex().IsMatch(authorization) ? ", algorithm=SHA-256" : "";
            authorization += _opaque.Length > 0 ? ", " + _opaque : "";
        }

        request.Headers["Authorization"] = authorization;
    }

    [GeneratedRegex("\\bopaque=\"[^\"]*\"", RegexOptions.IgnoreCase)]
    private static partial Regex OpaqueRegex();

    [GeneratedRegex(", response=\"[0-9a-f]{64}\"")]
    private static partial Regex Sha256ResponseRegex();
}
