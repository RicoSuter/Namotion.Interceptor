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
    private static readonly XNamespace Envelope = "http://www.w3.org/2003/05/soap-envelope";

    private static readonly XmlReaderSettings ReaderSettings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <param name="request">The element for the body, whose name is the one of the action.</param>
    /// <param name="login">The element for the header, or null.</param>
    public static HttpContent Create(XElement request, XElement? login)
    {
        var envelope = new XElement(Envelope + "Envelope",
            login is null ? null : new XElement(Envelope + "Header", login),
            new XElement(Envelope + "Body", request));
        var action = new NameValueHeaderValue("action", $"\"{request.Name.NamespaceName}/{request.Name.LocalName}\"");
        return new ByteArrayContent(Encoding.UTF8.GetBytes(
            """<?xml version="1.0" encoding="utf-8"?>""" + envelope.ToString(SaveOptions.DisableFormatting)))
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/soap+xml", "utf-8") { Parameters = { action } } }
        };
    }

    /// <summary>Returns the element in the body of a message, or null when the message is damaged or contains a DTD.</summary>
    public static XElement? ReadBody(byte[] message)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(message), ReaderSettings);
            return Find(XElement.Load(reader), "Body")?.Elements().FirstOrDefault();
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>Whether the body says that the login was refused.</summary>
    public static bool IsLoginFault(XElement? body) =>
        body?.Name.LocalName == "Fault" &&
        body.Descendants().Any(element => element.Name.LocalName == "Value" && element.Value.Split(':')[^1] is "NotAuthorized" or "FailedAuthentication");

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
