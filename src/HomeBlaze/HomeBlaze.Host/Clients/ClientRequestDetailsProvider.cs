using HomeBlaze.Services.Clients;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;

namespace HomeBlaze.Host.Clients;

/// <summary>
/// The IP address and user agent of the request that loaded the page. The prerendered page and the interactive circuit read the same values.
/// </summary>
/// <remarks>Resolve it during the first render of a circuit: the values handed over from the prerender are available only until that render completes.</remarks>
public sealed class ClientRequestDetailsProvider : IDisposable
{
    private const string StateKey = "client-request-details";

    private readonly PersistingComponentStateSubscription _persistingSubscription;

    public ClientRequestDetailsProvider(PersistentComponentState applicationState, IHttpContextAccessor httpContextAccessor)
    {
        // Only the prerender has the request, so it hands the details over to the circuit.
        if (applicationState.TryTakeFromJson<ClientRequestDetails>(StateKey, out var persisted) && persisted is not null)
        {
            Details = persisted;
        }
        else if (httpContextAccessor.HttpContext is { } httpContext)
        {
            Details = ClientRequestDetails.Create(httpContext.Connection.RemoteIpAddress, httpContext.Request.Headers.UserAgent.ToString());
        }
        else
        {
            Details = ClientRequestDetails.None;
        }

        _persistingSubscription = applicationState.RegisterOnPersisting(() =>
        {
            applicationState.PersistAsJson(StateKey, Details);
            return Task.CompletedTask;
        }, RenderMode.InteractiveServer);
    }

    /// <summary>
    /// Gets the details of the request that loaded the page, or <see cref="ClientRequestDetails.None"/> when there was none.
    /// </summary>
    public ClientRequestDetails Details { get; }

    public void Dispose() => _persistingSubscription.Dispose();
}
