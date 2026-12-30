using System.Globalization;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests.Movement;

/// <summary>A camera that records how it is moved.</summary>
[InterceptorSubject]
public partial class TestMovableCamera : IImageProvider, ICameraMovementController
{
    /// <summary>What the camera can move, once the test gives it.</summary>
    public TaskCompletionSource<CameraMovementCapabilities> Capabilities { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int CapabilitiesRequestCount { get; private set; }

    /// <summary>The speeds of each move, and "Stop" for each stop.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>What a move waits for before the camera answers it.</summary>
    public Task Answering { get; set; } = Task.CompletedTask;

    /// <summary>What a call throws, or null.</summary>
    public Exception? Failure { get; set; }

    public Task<Image?> GetImageAsync(ImageRequest request, CancellationToken cancellationToken) => Task.FromResult<Image?>(null);

    public Task<CameraMovementCapabilities> GetMovementCapabilitiesAsync(CancellationToken cancellationToken)
    {
        CapabilitiesRequestCount++;
        return Capabilities.Task.WaitAsync(cancellationToken);
    }

    public async Task MoveAsync(decimal pan, decimal tilt, decimal zoom, CancellationToken cancellationToken)
    {
        var recorded = Record(string.Create(CultureInfo.InvariantCulture, $"{pan} {tilt} {zoom}"));
        await Answering;
        await recorded;
    }

    public Task StopMovementAsync(CancellationToken cancellationToken) => Record("Stop");

    private Task Record(string call)
    {
        Calls.Add(call);
        return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
    }
}
