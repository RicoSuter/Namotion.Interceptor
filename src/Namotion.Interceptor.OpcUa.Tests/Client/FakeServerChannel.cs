using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

/// <summary>
/// A transport channel that answers the requests a load and its subscriptions send in memory. Requests it does not
/// model are answered with an empty response.
/// </summary>
internal sealed class FakeServerChannel(ITelemetryContext telemetry) : ITransportChannel
{
    /// <summary>
    /// Returns the references of a node, of which a browse gets the ones of its direction.
    /// </summary>
    public Func<NodeId, ReferenceDescriptionCollection> Browse { get; set; } = _ => [];

    public Func<NodeId, StatusCode> BrowseStatus { get; set; } = _ => StatusCodes.Good;

    public Func<ReadValueId, DataValue>? Read { get; set; }

    public StatusCode MonitoredItemStatus { get; set; } = StatusCodes.Good;

    public Func<IServiceRequest, Task>? BeforeResponseAsync { get; set; }

    public TransportChannelFeatures SupportedFeatures => TransportChannelFeatures.None;

    public EndpointDescription EndpointDescription { get; } = new("opc.tcp://localhost:4840");

    public EndpointConfiguration EndpointConfiguration { get; } = EndpointConfiguration.Create();

    public IServiceMessageContext MessageContext { get; } = new ServiceMessageContext(telemetry);

    public int OperationTimeout { get; set; } = 30_000;

    /// <summary>
    /// Creates a session that sends its requests over this channel and reports itself as connected.
    /// </summary>
    public Session CreateSession()
    {
        var applicationConfiguration = new ApplicationConfiguration(telemetry)
        {
            ApplicationName = "Test",
            ApplicationType = ApplicationType.Client,
            ClientConfiguration = new ClientConfiguration(),
            SecurityConfiguration = new SecurityConfiguration(),
            CertificateValidator = new CertificateValidator(telemetry)
        };

        var session = new Session(this, applicationConfiguration, new ConfiguredEndpoint(null, EndpointDescription, EndpointConfiguration));
        session.SessionCreated(new NodeId(1u), new NodeId(2u));
        return session;
    }

    public async ValueTask<IServiceResponse> SendRequestAsync(IServiceRequest request, CancellationToken ct = default)
    {
        if (BeforeResponseAsync is { } beforeResponse)
        {
            await beforeResponse(request).ConfigureAwait(false);
        }

        var response = CreateResponse(request);
        response.ResponseHeader.RequestHandle = request.RequestHeader.RequestHandle;
        response.ResponseHeader.Timestamp = DateTime.UtcNow;
        return response;
    }

    private IServiceResponse CreateResponse(IServiceRequest request) => request switch
    {
        BrowseRequest browse => new BrowseResponse
        {
            Results = [.. browse.NodesToBrowse.Select(node => new BrowseResult
            {
                StatusCode = BrowseStatus(node.NodeId),
                References = [.. Browse(node.NodeId).Where(reference =>
                    node.BrowseDirection == BrowseDirection.Both || reference.IsForward == (node.BrowseDirection == BrowseDirection.Forward))]
            })]
        },
        ReadRequest read when Read is not null => new ReadResponse { Results = [.. read.NodesToRead.Select(Read)] },
        CreateSubscriptionRequest createSubscription => new CreateSubscriptionResponse
        {
            SubscriptionId = 1,
            RevisedPublishingInterval = createSubscription.RequestedPublishingInterval,
            RevisedLifetimeCount = createSubscription.RequestedLifetimeCount,
            RevisedMaxKeepAliveCount = createSubscription.RequestedMaxKeepAliveCount
        },
        SetPublishingModeRequest setPublishingMode => new SetPublishingModeResponse
        {
            Results = [.. setPublishingMode.SubscriptionIds.Select(_ => (StatusCode)StatusCodes.Good)]
        },
        CreateMonitoredItemsRequest createMonitoredItems => new CreateMonitoredItemsResponse
        {
            Results =
            [
                .. createMonitoredItems.ItemsToCreate.Select(item => new MonitoredItemCreateResult
                {
                    StatusCode = MonitoredItemStatus,
                    MonitoredItemId = StatusCode.IsGood(MonitoredItemStatus) ? item.RequestedParameters.ClientHandle : 0,
                    RevisedSamplingInterval = 100,
                    RevisedQueueSize = 1
                })
            ]
        },
        _ => (IServiceResponse)Activator.CreateInstance(typeof(ReadResponse).Assembly.GetType(
            request.GetType().FullName!.Replace("Request", "Response", StringComparison.Ordinal), throwOnError: true)!)!
    };

    public ValueTask ReconnectAsync(ITransportWaitingConnection? connection = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public ValueTask CloseAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public void Dispose()
    {
    }
}
