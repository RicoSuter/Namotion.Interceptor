using System.Collections.Concurrent;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Tests.Client;

/// <summary>
/// A transport channel that answers the requests of a real <see cref="Session"/> in memory, as a server would: it creates
/// subscriptions and monitored items, and answers every read with <c>BadNodeIdUnknown</c>. Requests it does not model are
/// answered with an empty response.
/// </summary>
internal sealed class FakeServerChannel(ITelemetryContext telemetry) : ITransportChannel
{
    private readonly ConcurrentQueue<IServiceRequest> _requests = new();

    /// <summary>
    /// Gets or sets the status the creation of a monitored item reports. Defaults to good.
    /// </summary>
    public Func<MonitoredItemCreateRequest, StatusCode> GetMonitoredItemStatus { get; set; } = _ => StatusCodes.Good;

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

    public ValueTask<IServiceResponse> SendRequestAsync(IServiceRequest request, CancellationToken ct = default)
    {
        _requests.Enqueue(request);
        return ValueTask.FromResult(CreateResponse(request));
    }

    private IServiceResponse CreateResponse(IServiceRequest request)
    {
        var header = new ResponseHeader { RequestHandle = request.RequestHeader.RequestHandle, Timestamp = DateTime.UtcNow };
        switch (request)
        {
            case CreateSubscriptionRequest createSubscription:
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
                return new ReadResponse
                {
                    ResponseHeader = header,
                    Results = new DataValueCollection(read.NodesToRead.Select(_ => new DataValue(StatusCodes.BadNodeIdUnknown))),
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
