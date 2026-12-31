using System.Text.Json;

namespace Namotion.Matter.Server.Protocol;

/// <summary>
/// A request whose task completes with its result, read by a delegate while the response is valid, or fails with
/// its error. An answer that cannot be read fails as <see cref="MatterException"/> with the read error as inner exception.
/// </summary>
internal sealed class MatterServerPendingRequest<T>(string command, Func<JsonElement, T> readResult)
    : TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously), IMatterServerPendingRequest
{
    public void Complete(JsonElement response)
    {
        try
        {
            if (response.TryGetProperty("error_code", out _))
            {
                TrySetException(MatterServerMessages.ReadError(response));
            }
            else
            {
                TrySetResult(readResult(response.TryGetProperty("result", out var result) ? result : default));
            }
        }
        catch (Exception exception) when (MatterServerMessages.IsReadFailure(exception))
        {
            FailUnreadable(exception);
        }
        catch (Exception exception)
        {
            // A request without timeout, such as commissioning, would otherwise wait forever.
            TrySetException(exception);
            throw;
        }
    }

    public void FailUnreadable(Exception readError) =>
        TrySetException(new MatterException($"The Matter server's answer to '{command}' could not be read.", readError));

    public void Fail(Exception exception) => TrySetException(exception);
}
