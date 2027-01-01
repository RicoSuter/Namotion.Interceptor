using System.Net.Http.Headers;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Writes and reads the messages of ONVIF, which are SOAP 1.2. Names in an answer are compared without their namespace,
/// because some cameras use an unusual one.
/// </summary>
internal static class OnvifMessage
{
    private const int MaximumDepth = 32;

    private static readonly XNamespace Envelope = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Addressing = "http://www.w3.org/2005/08/addressing";

    private static readonly XmlReaderSettings ReaderSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <param name="request">What to ask.</param>
    /// <param name="login">The element for the header, or null.</param>
    public static HttpContent Create(OnvifRequest request, XElement? login)
    {
        var envelope = new XElement(Envelope + "Envelope",
            login is null && request.Action is null ? null : new XElement(Envelope + "Header", CreateAddressing(request), login),
            new XElement(Envelope + "Body", request.Body));
        var action = new NameValueHeaderValue("action", $"\"{request.Action ?? $"{request.Body.Name.NamespaceName}/{request.Body.Name.LocalName}"}\"");
        return new ByteArrayContent(Encoding.UTF8.GetBytes(
            """<?xml version="1.0" encoding="utf-8"?>""" + envelope.ToString(SaveOptions.DisableFormatting)))
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/soap+xml", "utf-8") { Parameters = { action } } }
        };
    }

    private static XElement[] CreateAddressing(OnvifRequest request) => request.Action is null
        ? []
        :
        [
            new XElement(Addressing + "Action", request.Action),
            new XElement(Addressing + "To", request.Address.AbsoluteUri),
            .. request.ReferenceParameters.Select(CreateReferenceParameter)
        ];

    private static XElement CreateReferenceParameter(XElement parameter)
    {
        var header = new XElement(parameter);
        header.SetAttributeValue(Addressing + "IsReferenceParameter", "true");
        return header;
    }

    /// <summary>
    /// Returns the element in the body of a message, or null when the message is damaged, contains a DTD or is nested too
    /// deeply. Zero bytes at the end are ignored, because a camera can send the end of its text along.
    /// </summary>
    public static XElement? ReadBody(byte[] message)
    {
        try
        {
            var length = message.AsSpan().TrimEnd((byte)0).Length;

            // Before the tree is built, because XElement.Value needs stack for each level, which would end the process.
            using var depthReader = XmlReader.Create(new MemoryStream(message, 0, length), ReaderSettings);
            while (depthReader.Read())
            {
                if (depthReader.Depth > MaximumDepth)
                {
                    return null;
                }
            }

            using var reader = XmlReader.Create(new MemoryStream(message, 0, length), ReaderSettings);
            return Find(XElement.Load(reader), "Body")?.Elements().FirstOrDefault();
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>Whether the body says that the login was refused, also in the form of SOAP 1.1.</summary>
    public static bool IsLoginFault(XElement? body) =>
        body?.Name.LocalName == "Fault" &&
        body.Descendants().Any(element => element.Name.LocalName is "Value" or "faultcode" && element.Value.Trim().Split(':')[^1] is "NotAuthorized" or "FailedAuthentication");

    /// <summary>Follows the names from an element to its first descendant with that path, or null.</summary>
    public static XElement? Find(XElement? element, params ReadOnlySpan<string> path)
    {
        foreach (var name in path)
        {
            element = element?.Elements().FirstOrDefault(child => child.Name.LocalName == name);
        }

        return element;
    }
}
