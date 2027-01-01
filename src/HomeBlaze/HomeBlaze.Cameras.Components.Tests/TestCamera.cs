using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>A camera whose captures the test gives.</summary>
[InterceptorSubject]
public partial class TestCamera : ICamera, IMonitoredService, ITitleProvider
{
    public partial Image? LatestImage { get; set; }

    public partial ServiceStatus Status { get; set; }

    public partial string? StatusMessage { get; set; }

    public string? Title { get; init; } = "Driveway";

    /// <summary>Whether a captured image becomes the latest one, as the contract of a camera wants.</summary>
    public bool IsLatestImageSet { get; init; } = true;

    public int CaptureCount { get; private set; }

    public Func<Task<Image?>> Capture { get; set; } = () => Task.FromResult<Image?>(null);

    public async Task<Image?> CaptureImageAsync(CancellationToken cancellationToken)
    {
        CaptureCount++;
        var image = await Capture();
        if (IsLatestImageSet)
        {
            LatestImage = image ?? LatestImage;
        }

        return image;
    }
}
