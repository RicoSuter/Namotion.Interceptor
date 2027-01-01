using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>
/// Asks a camera for its motion with a subscription that it answers itself, called pull point in ONVIF. Failures are the ones of
/// <see cref="OnvifClient"/>. Not thread-safe, like the client.
/// </summary>
/// <param name="client">The client, which nothing else may use.</param>
internal sealed class OnvifMotionEvents(OnvifClient client)
{
    /// <summary>How long a subscription lasts without <see cref="RenewAsync"/>.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private const string Notifications = "http://docs.oasis-open.org/wsn/b-2";
    private const string SubscriptionManager = "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager";
    private const int MaximumSources = 64;
    private const int MaximumSourceLength = 1024;
    private const int MaximumParameterNodes = 64;

    // What reports motion now, such as one of several rules or lenses. The names come from the camera.
    private readonly HashSet<string> _movingSources = [];
    private Uri? _subscriptionAddress;
    private XElement[] _subscriptionParameters = [];

    /// <summary>Starts a subscription, which knows of no motion yet.</summary>
    public async Task SubscribeAsync(CancellationToken cancellationToken)
    {
        _movingSources.Clear();
        _subscriptionAddress = null;

        var eventsAddress = await client.GetEventsAddressAsync(cancellationToken).ConfigureAwait(false)
            ?? throw client.CreateException("offers no events over ONVIF, so it cannot report motion.");
        var body = XElement.Parse(
            $"""<CreatePullPointSubscription xmlns="http://www.onvif.org/ver10/events/wsdl"><InitialTerminationTime>PT{Lifetime.TotalSeconds:0}S</InitialTerminationTime></CreatePullPointSubscription>""");
        var action = $"{body.Name.NamespaceName}/EventPortType/CreatePullPointSubscriptionRequest";
        var answer = await client.SendAsync(new OnvifRequest(eventsAddress, body) { Action = action }, cancellationToken).ConfigureAwait(false);
        var subscription = OnvifMessage.Find(answer, "SubscriptionReference");
        _subscriptionParameters = OnvifMessage.Find(subscription, "ReferenceParameters")?.Elements().ToArray() ?? [];

        // Every request writes them again, which can take minutes when they declare thousands of namespaces. So they are counted
        // before they are written, and Attributes includes these declarations.
        if (_subscriptionParameters.DescendantsAndSelf().Sum(element => 1 + element.Attributes().Count()) > MaximumParameterNodes)
        {
            throw client.CreateException(OnvifClient.Unreadable);
        }

        _subscriptionAddress = client.MoveToHost(OnvifMessage.Find(subscription, "Address")?.Value, "http");
    }

    /// <summary>
    /// Returns whether anything reports motion, as soon as the camera has something to report, or nothing for the given time.
    /// </summary>
    public async Task<bool> PullAsync(TimeSpan waitTime, CancellationToken cancellationToken)
    {
        var body = XElement.Parse(
            $"""<PullMessages xmlns="http://www.onvif.org/ver10/events/wsdl"><Timeout>PT{waitTime.TotalSeconds:0}S</Timeout><MessageLimit>20</MessageLimit></PullMessages>""");
        var action = $"{body.Name.NamespaceName}/PullPointSubscription/PullMessagesRequest";
        var answer = await SendAsync(body, action, waitTime, cancellationToken).ConfigureAwait(false);
        foreach (var notification in answer.Elements().Where(element => element.Name.LocalName == "NotificationMessage"))
        {
            ReadNotification(notification);
        }

        return _movingSources.Count > 0;
    }

    /// <summary>Lets the subscription last for its <see cref="Lifetime"/> from now on.</summary>
    public Task RenewAsync(CancellationToken cancellationToken) => SendAsync(
        XElement.Parse($"""<Renew xmlns="{Notifications}"><TerminationTime>PT{Lifetime.TotalSeconds:0}S</TerminationTime></Renew>"""),
        $"{SubscriptionManager}/RenewRequest", TimeSpan.Zero, cancellationToken);

    /// <summary>Ends the subscription, if there is one.</summary>
    public async Task UnsubscribeAsync(CancellationToken cancellationToken)
    {
        if (_subscriptionAddress is not null)
        {
            await SendAsync(
                XElement.Parse($"""<Unsubscribe xmlns="{Notifications}"/>"""),
                $"{SubscriptionManager}/UnsubscribeRequest", TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<XElement> SendAsync(XElement body, string action, TimeSpan waitTime, CancellationToken cancellationToken)
    {
        var address = _subscriptionAddress ?? throw new InvalidOperationException("There is no subscription.");
        var request = new OnvifRequest(address, body) { Action = action, ReferenceParameters = _subscriptionParameters, WaitTime = waitTime };
        return client.SendAsync(request, cancellationToken);
    }

    /// <summary>Takes over a message about motion and ignores every other one, because the camera also reports what is not read here.</summary>
    private void ReadNotification(XElement notification)
    {
        // The parts of a topic can have a prefix, which each camera chooses itself.
        var topic = string.Join('/', (OnvifMessage.Find(notification, "Topic")?.Value ?? "").Split('/').Select(part => part.Trim().Split(':')[^1]));
        if (GetValueName(topic) is not { } valueName)
        {
            return;
        }

        var message = OnvifMessage.Find(notification, "Message", "Message");
        var source = string.Join('\n', GetItems(message, "Source").Select(item => $"{item.Name}={item.Value}").Prepend(topic));
        var isMotion = ReadIsMotion(message, valueName);
        if (isMotion == false)
        {
            _movingSources.Remove(source);
        }
        else if (isMotion == true && source.Length <= MaximumSourceLength && _movingSources.Count < MaximumSources)
        {
            _movingSources.Add(source);
        }
    }

    private static string? GetValueName(string topic) => topic switch
    {
        "RuleEngine/CellMotionDetector/Motion" => "IsMotion",
        "VideoSource/MotionAlarm" => "State",
        _ => null
    };

    /// <summary>A message about a source that is deleted may have no value.</summary>
    private static bool? ReadIsMotion(XElement? message, string valueName)
    {
        if (message?.Attribute("PropertyOperation")?.Value == "Deleted")
        {
            return false;
        }

        return GetItems(message, "Data").FirstOrDefault(item => item.Name == valueName).Value switch
        {
            "true" or "1" => true,
            "false" or "0" => false,
            _ => null
        };
    }

    private static IEnumerable<(string? Name, string? Value)> GetItems(XElement? message, string part) =>
        (OnvifMessage.Find(message, part)?.Elements() ?? [])
        .Where(element => element.Name.LocalName == "SimpleItem")
        .Select(element => (element.Attribute("Name")?.Value, element.Attribute("Value")?.Value.Trim()));
}
