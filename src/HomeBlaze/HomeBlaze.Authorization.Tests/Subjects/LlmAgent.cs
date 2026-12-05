using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

// A stand-in with the full name of the agent type, which this test project does not reference.
namespace HomeBlaze.AI.Agents;

[InterceptorSubject]
public partial class LlmAgent
{
    [State]
    public partial string? Status { get; set; }

    [Configuration]
    public partial string? Model { get; set; }

    [Operation]
    public Task StopAsync() => Task.CompletedTask;
}
