using System.Globalization;
using System.Text;
using System.Xml;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// What a camera answers to the discovery query of ONVIF, which is a WS-Discovery probe.
/// </summary>
/// <param name="Name">The name the camera announces, or null.</param>
/// <param name="Model">The model the camera announces, or null.</param>
/// <param name="Port">The port of ONVIF on the host that answered, 80 when the answer names none.</param>
/// <remarks>
/// Any host can answer, so name and model are read without control and format characters, trimmed and cut to
/// <see cref="MaximumTextLength"/> characters.
/// </remarks>
internal sealed record OnvifDiscoveryMessage(string? Name, string? Model, int Port)
{
    private const int DefaultPort = 80;
    private const int MaximumTextLength = 64;
    private const int MaximumDepth = 32;
    private const string NameScope = "onvif://www.onvif.org/name/";
    private const string ModelScope = "onvif://www.onvif.org/hardware/";

    private static readonly XmlReaderSettings ReaderSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 64 * 1024
    };

    /// <summary>Creates a probe for cameras. Its message ID is new, because a camera ignores a message it has already seen.</summary>
    public static byte[] CreateProbe() => Encoding.UTF8.GetBytes(
        $"""
         <?xml version="1.0" encoding="utf-8"?>
         <e:Envelope xmlns:e="http://www.w3.org/2003/05/soap-envelope" xmlns:a="http://schemas.xmlsoap.org/ws/2004/08/addressing" xmlns:d="http://schemas.xmlsoap.org/ws/2005/04/discovery" xmlns:dn="http://www.onvif.org/ver10/network/wsdl">
         <e:Header>
         <a:MessageID>uuid:{Guid.NewGuid()}</a:MessageID>
         <a:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</a:To>
         <a:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</a:Action>
         </e:Header>
         <e:Body><d:Probe><d:Types>dn:NetworkVideoTransmitter</d:Types></d:Probe></e:Body>
         </e:Envelope>
         """);

    /// <summary>Reads the first camera of an answer. Names are compared without their namespace.</summary>
    /// <param name="payload">The answer, at most 64 kB.</param>
    /// <param name="hostAddress">The address the answer came from.</param>
    /// <returns>The camera, or null when the answer is of another device, damaged, or beyond the limits.</returns>
    public static OnvifDiscoveryMessage? TryParse(byte[] payload, string hostAddress)
    {
        OnvifDiscoveryMessage? message = null;
        string? element = null, types = null, scopes = null, addresses = null;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(payload), ReaderSettings);
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element when reader.Depth > MaximumDepth:
                        return null;
                    case XmlNodeType.Element:
                        element = reader.LocalName;
                        break;
                    case XmlNodeType.Text when element == "Types":
                        types = reader.Value;
                        break;
                    case XmlNodeType.Text when element == "Scopes":
                        scopes = reader.Value;
                        break;
                    case XmlNodeType.Text when element == "XAddrs":
                        addresses = reader.Value;
                        break;
                    case XmlNodeType.EndElement when reader.LocalName == "ProbeMatch":
                        message ??= Create(types, scopes, addresses, hostAddress);
                        types = scopes = addresses = null;
                        break;
                }
            }
        }
        catch (XmlException)
        {
            return null;
        }

        return message;
    }

    private static OnvifDiscoveryMessage? Create(string? types, string? scopes, string? addresses, string hostAddress) =>
        SplitList(types).Any(type => type[(type.IndexOf(':') + 1)..] == "NetworkVideoTransmitter")
            ? new OnvifDiscoveryMessage(FindScope(scopes, NameScope), FindScope(scopes, ModelScope), FindPort(addresses, hostAddress))
            : null;

    private static string? FindScope(string? scopes, string prefix) =>
        SplitList(scopes)
            .Where(scope => scope.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(scope => ReadText(scope[prefix.Length..]))
            .FirstOrDefault(text => text is not null);

    private static int FindPort(string? addresses, string hostAddress) =>
        SplitList(addresses)
            .Select(address => Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == "http" && url.Host == hostAddress ? url.Port : 0)
            .FirstOrDefault(port => port > 0, DefaultPort);

    private static string[] SplitList(string? list) =>
        list?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    private static string? ReadText(string encoded)
    {
        var characters = Uri.UnescapeDataString(encoded).EnumerateRunes()
            .Where(character => !Rune.IsControl(character) && Rune.GetUnicodeCategory(character) != UnicodeCategory.Format)
            .Take(MaximumTextLength);
        var text = string.Concat(characters).Trim();
        return text.Length == 0 ? null : text;
    }
}
