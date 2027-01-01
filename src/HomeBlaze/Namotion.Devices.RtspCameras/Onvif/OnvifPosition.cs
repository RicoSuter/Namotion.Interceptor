using System.Globalization;
using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>Where a camera looks, or where it should move to, in the units that ONVIF calls generic.</summary>
/// <param name="Pan">From -1 to 1, where right is positive, or null when it is not known or should stay.</param>
/// <param name="Tilt">From -1 to 1, where up is positive, or null when it is not known or should stay.</param>
/// <param name="Zoom">From 0 to 1, or null when it is not known or should stay.</param>
internal readonly record struct OnvifPosition(decimal? Pan, decimal? Tilt, decimal? Zoom)
{
    /// <summary>Reads the answer about the status of the movement. What it does not name in the generic range is not known.</summary>
    public static OnvifPosition Read(XElement answer)
    {
        var position = OnvifMessage.Find(answer, "PTZStatus", "Position");
        var panTilt = OnvifMessage.Find(position, "PanTilt");
        return new OnvifPosition(ReadPart(panTilt, "x", -1), ReadPart(panTilt, "y", -1), ReadPart(OnvifMessage.Find(position, "Zoom"), "x", 0));
    }

    /// <summary>Writes the elements that name the position in a request, without the ones for what should stay.</summary>
    public string ToXml()
    {
        var panTilt = string.Create(CultureInfo.InvariantCulture, $"""<PanTilt x="{Pan}" y="{Tilt}" space="http://www.onvif.org/ver10/tptz/PanTiltSpaces/PositionGenericSpace" xmlns="http://www.onvif.org/ver10/schema"/>""");
        var zoom = string.Create(CultureInfo.InvariantCulture, $"""<Zoom x="{Zoom}" space="http://www.onvif.org/ver10/tptz/ZoomSpaces/PositionGenericSpace" xmlns="http://www.onvif.org/ver10/schema"/>""");
        return (Pan is null ? "" : panTilt) + (Zoom is null ? "" : zoom);
    }

    private static decimal? ReadPart(XElement? element, string name, decimal minimum)
    {
        // Without a name, it is the default unit of the camera, which is usually this one.
        var isGeneric = element?.Attribute("space")?.Value.EndsWith("/PositionGenericSpace", StringComparison.Ordinal) ?? true;
        return isGeneric && decimal.TryParse(element?.Attribute(name)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
            Math.Clamp(value, minimum, 1) == value
            ? value
            : null;
    }
}
