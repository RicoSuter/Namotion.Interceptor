using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>A question to a service of a camera.</summary>
/// <param name="Address">The address of the service, on the host of the device service.</param>
/// <param name="Body">The element for the body, whose name with "Response" is the one of the answer.</param>
internal sealed record OnvifRequest(Uri Address, XElement Body)
{
    /// <summary>
    /// The action as the standard names it, which is then also sent as WS-Addressing, together with the address. Null when it is
    /// the name of the body.
    /// </summary>
    public string? Action { get; init; }

    /// <summary>
    /// The reference parameters that the camera has named together with the address. They are sent back with
    /// <see cref="Action"/>, because they can be what identifies a subscription.
    /// </summary>
    public IReadOnlyList<XElement> ReferenceParameters { get; init; } = [];

    /// <summary>How long the camera may wait before it answers, in addition to the time that it has for every answer.</summary>
    public TimeSpan WaitTime { get; init; }
}
