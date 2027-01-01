using System.Diagnostics.CodeAnalysis;
using System.Text;
using Namotion.Devices.RtspCameras.H264;
using Rtsp.Messages;
using Rtsp.Sdp;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>What a camera says about its video before it sends it.</summary>
internal sealed record VideoDescription(string StreamUrl, string TrackUrl, int PayloadType, H264Format? Format)
{
    /// <summary>
    /// Reads the H.264 video from the answer to a DESCRIBE of <paramref name="url"/>. The format is null when the
    /// description has no usable parameter sets. Throws when there is no H.264 video that can be used.
    /// </summary>
    public static VideoDescription Read(RtspResponse answer, string url, RtspConnectionOptions options)
    {
        var description = SdpFile.ReadLoose(new StringReader(Encoding.UTF8.GetString(answer.Data.Span)));
        var baseUrl = answer.Headers.TryGetValue("Content-Base", out var contentBase) && IsAbsolute(contentBase) ? contentBase : url;
        var sessionControl = GetControl(description.Attributs);
        if (IsAbsolute(sessionControl))
        {
            baseUrl = sessionControl;
        }

        var videos = description.Medias.Where(media => media.MediaType == Media.MediaTypes.video).ToList();
        var map = videos.SelectMany(media => media.Attributs).OfType<AttributRtpMap>().FirstOrDefault(map => string.Equals(GetEncodingName(map), "H264", StringComparison.OrdinalIgnoreCase));
        if (map is null)
        {
            throw options.CreateException(videos.Count == 0
                ? "sent data that cannot be read."
                : $"sends {GetCodecName(videos[0])}. Only H.264 is supported: change the video format in the app of the camera, or use the address of a stream that sends H.264.");
        }

        var video = videos.Find(media => media.Attributs.Contains(map))!;
        var parameters = video.Attributs.OfType<AttributFmtp>().FirstOrDefault(parameters => parameters.PayloadNumber == map.PayloadNumber);
        if (parameters?["packetization-mode"] == "2")
        {
            throw options.CreateException("sends its video in an order that is not supported.");
        }

        return new VideoDescription(
            GetUrl(baseUrl, sessionControl), GetUrl(baseUrl, GetControl(video.Attributs)), map.PayloadNumber,
            ReadFormat(parameters?["sprop-parameter-sets"] ?? ""));
    }

    /// <summary>Only known names, because the text comes from the camera.</summary>
    private static string GetCodecName(Media video)
    {
        const int motionJpeg = 26; // Needs no name, RFC 3551
        var name = GetEncodingName(video.Attributs.OfType<AttributRtpMap>().FirstOrDefault()) ?? (video.PayloadType == motionJpeg ? "JPEG" : "");
        return name.ToUpperInvariant() switch
        {
            "H265" => "H.265",
            "H266" => "H.266",
            "AV1" => "AV1",
            "JPEG" => "Motion JPEG",
            "MP4V-ES" => "MPEG-4 video",
            _ => "an unknown video format"
        };
    }

    /// <summary>Some cameras write several spaces before the name, which SharpRTSP takes for an empty name.</summary>
    private static string? GetEncodingName(AttributRtpMap? map) =>
        map?.Value.Split([' ', '/'], StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1);

    private static H264Format? ReadFormat(string parameterSets)
    {
        try
        {
            var units = parameterSets.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Convert.FromBase64String).ToList();
            return units is [var sequenceParameterSet, var pictureParameterSet, ..] ? H264Format.Parse(sequenceParameterSet, pictureParameterSet) : null;
        }
        catch (Exception exception) when (exception is FormatException or CameraException)
        {
            // The video can still bring good ones.
            return null;
        }
    }

    private static string? GetControl(IEnumerable<Attribut> attributes) =>
        attributes.FirstOrDefault(attribute => attribute.Key == "control")?.Value;

    private static string GetUrl(string baseUrl, string? control)
    {
        if (string.IsNullOrEmpty(control) || control == "*")
        {
            return baseUrl;
        }

        // Cameras expect one text after the other, also when the address ends with a query.
        return IsAbsolute(control) ? control : $"{baseUrl.TrimEnd('/')}/{control}";
    }

    private static bool IsAbsolute([NotNullWhen(true)] string? url) => url?.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) == true;
}
