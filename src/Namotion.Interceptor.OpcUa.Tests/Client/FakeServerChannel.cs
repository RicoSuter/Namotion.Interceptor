using System.Collections.Concurrent;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

/// <summary>
/// A transport channel that answers the requests of a real <see cref="Session"/> in memory, as a server with the address
/// space of <see cref="Browse"/> would: it browses, creates subscriptions and monitored items, and reads values.
/// Requests it does not model are answered with an empty response.
/// </summary>
internal sealed class FakeServerChannel(ITelemetryContext telemetry) : ITransportChannel
{
    private readonly ConcurrentQueue<IServiceRequest> _requests = new();

    /// <summary>
    /// Gets or sets the references a browse of a node returns. Defaults to none.
    /// </summary>
    public Func<NodeId, ReferenceDescriptionCollection> Browse { get; set; } = _ => [];

    /// <summary>
    /// Gets or sets what runs before a browse of a node is answered, for example to hold it.
    /// </summary>
    public Func<NodeId, Task>? BeforeBrowseAsync { get; set; }

    /// <summary>
    /// Gets or sets the error a browse fails with, after <see cref="BeforeBrowseAsync"/>, or null.
    /// </summary>
    public Exception? BrowseError { get; set; }

    /// <summary>
    /// Gets or sets the status the creation of a monitored item reports. Defaults to good.
    /// </summary>
    public Func<MonitoredItemCreateRequest, StatusCode> GetMonitoredItemStatus { get; set; } = _ => StatusCodes.Good;

    /// <summary>
    /// Gets or sets the error a subscription creation fails with, or null.
    /// </summary>
    public Exception? CreateSubscriptionError { get; set; }

    /// <summary>
    /// Gets or sets the error a read fails with, or null.
    /// </summary>
    public Exception? ReadError { get; set; }

    /// <summary>
    /// Gets or sets the value a read of a node returns.
    /// </summary>
    public Func<NodeId, DataValue> Read { get; set; } = _ => new DataValue(StatusCodes.BadNodeIdUnknown);

    /// <summary>
    /// Gets or sets what runs when a request arrives, before it is answered.
    /// </summary>
    public Action<IServiceRequest>? OnRequest { get; set; }

    public TransportChannelFeatures SupportedFeatures => TransportChannelFeatures.None;

    public EndpointDescription EndpointDescription { get; } = new("opc.tcp://localhost:4840");

    public EndpointConfiguration EndpointConfiguration { get; } = EndpointConfiguration.Create();

    public IServiceMessageContext MessageContext { get; } = new ServiceMessageContext(telemetry);

    public int OperationTimeout { get; set; } = 30_000;

    /// <summary>
    /// Gets how many requests of type <typeparamref name="TRequest"/> arrived.
    /// </summary>
    public int Count<TRequest>() where TRequest : IServiceRequest => _requests.Count(request => request is TRequest);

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

        var endpoint = new ConfiguredEndpoint(
            null, new EndpointDescription("opc.tcp://localhost:4840"), EndpointConfiguration.Create());

        var session = new Session(this, applicationConfiguration, endpoint);
        session.SessionCreated(new NodeId(1u), new NodeId(2u));
        return session;
    }

    public static ReferenceDescription CreateReference(string browseName, NodeId nodeId, NodeClass nodeClass) =>
        new()
        {
            NodeId = new ExpandedNodeId(nodeId),
            BrowseName = new QualifiedName(browseName, 2),
            DisplayName = new LocalizedText(browseName),
            NodeClass = nodeClass
        };

    public async ValueTask<IServiceResponse> SendRequestAsync(IServiceRequest request, CancellationToken ct = default)
    {
        _requests.Enqueue(request);
        OnRequest?.Invoke(request);

        var header = new ResponseHeader { RequestHandle = request.RequestHeader.RequestHandle, Timestamp = DateTime.UtcNow };
        switch (request)
        {
            case BrowseRequest browse:
                var results = new BrowseResultCollection();
                foreach (var description in browse.NodesToBrowse)
                {
                    if (BeforeBrowseAsync is { } beforeBrowse)
                    {
                        await beforeBrowse(description.NodeId).ConfigureAwait(false);
                    }

                    if (BrowseError is { } browseError)
                    {
                        throw browseError;
                    }

                    results.Add(new BrowseResult { StatusCode = StatusCodes.Good, References = Browse(description.NodeId) });
                }

                return new BrowseResponse { ResponseHeader = header, Results = results, DiagnosticInfos = [] };

            case CreateSubscriptionRequest createSubscription:
                if (CreateSubscriptionError is { } createSubscriptionError)
                {
                    throw createSubscriptionError;
                }

                return new CreateSubscriptionResponse
                {
                    ResponseHeader = header,
                    SubscriptionId = 1,
                    RevisedPublishingInterval = createSubscription.RequestedPublishingInterval,
                    RevisedLifetimeCount = createSubscription.RequestedLifetimeCount,
                    RevisedMaxKeepAliveCount = createSubscription.RequestedMaxKeepAliveCount
                };

            case SetPublishingModeRequest setPublishingMode:
                return new SetPublishingModeResponse
                {
                    ResponseHeader = header,
                    Results = new StatusCodeCollection(setPublishingMode.SubscriptionIds.Select(_ => (StatusCode)StatusCodes.Good)),
                    DiagnosticInfos = []
                };

            case CreateMonitoredItemsRequest createMonitoredItems:
                return new CreateMonitoredItemsResponse
                {
                    ResponseHeader = header,
                    Results = new MonitoredItemCreateResultCollection(createMonitoredItems.ItemsToCreate.Select(item =>
                    {
                        var status = GetMonitoredItemStatus(item);
                        return new MonitoredItemCreateResult
                        {
                            StatusCode = status,
                            MonitoredItemId = StatusCode.IsGood(status) ? item.RequestedParameters.ClientHandle : 0,
                            RevisedSamplingInterval = 100,
                            RevisedQueueSize = 1
                        };
                    })),
                    DiagnosticInfos = []
                };

            case ReadRequest read:
                if (ReadError is { } readError)
                {
                    throw readError;
                }

                return new ReadResponse
                {
                    ResponseHeader = header,
                    Results = new DataValueCollection(read.NodesToRead.Select(node => Read(node.NodeId))),
                    DiagnosticInfos = []
                };

            default:
                var responseType = typeof(ReadResponse).Assembly.GetType(
                    request.GetType().FullName!.Replace("Request", "Response", StringComparison.Ordinal), throwOnError: true)!;
                var response = (IServiceResponse)Activator.CreateInstance(responseType)!;
                response.ResponseHeader.RequestHandle = header.RequestHandle;
                return response;
        }
    }

    public ValueTask ReconnectAsync(ITransportWaitingConnection? connection = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public ValueTask CloseAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    public void Dispose()
    {
    }
}
