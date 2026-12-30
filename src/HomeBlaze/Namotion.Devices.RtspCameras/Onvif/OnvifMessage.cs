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

    /// <summary>
    /// Returns the element in the body of a message, or null when the message is damaged, contains a DTD or is nested too
    /// deeply. Zero bytes at the end are ignored, because a camera can send the end of its text along.
    /// </summary>
    public static XElement? ReadBody(byte[] message)
    {
        try
        {
            // In UTF-16, the last character can have a zero byte of its own.
            var length = message is [0xFF, 0xFE, ..] or [_, 0, ..] ? message.Length : message.AsSpan().TrimEnd((byte)0).Length;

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
        body.Descendants().Any(element => element.Name.LocalName is "Value" or "faultcode" && element.Value.Split(':')[^1] is "NotAuthorized" or "FailedAuthentication");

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
