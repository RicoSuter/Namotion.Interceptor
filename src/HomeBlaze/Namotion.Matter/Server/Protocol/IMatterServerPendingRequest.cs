using System.Text.Json;

namespace Namotion.Matter.Server.Protocol;

/// <summary>A request that waits for its answer; only the side that removed it from the pending requests completes it.</summary>
internal interface IMatterServerPendingRequest
{
    /// <summary>Completes the request with the response that answers it.</summary>
    /// <param name="response">The response, which is only valid during the call.</param>
    void Complete(JsonElement response);

    /// <summary>Fails the request with an answer that could not be read, as <see cref="MatterException"/>.</summary>
    void FailUnreadable(Exception readError);

    /// <summary>Fails the request with the exception of a closed connection.</summary>
    void Fail(Exception exception);
}
