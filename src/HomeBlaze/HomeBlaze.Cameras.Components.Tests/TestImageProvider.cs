using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>An image source without <see cref="ICameraState"/>, whose answers the test gives.</summary>
[InterceptorSubject]
public partial class TestImageProvider : IImageProvider, ITitleProvider
{
    public string Title => "Doorbell";

    public int RequestCount { get; private set; }

    public ImageRequest? LastRequest { get; private set; }

    public Func<CancellationToken, Task<Image?>> Answer { get; set; } = _ => Task.FromResult<Image?>(null);

    public Task<Image?> GetImageAsync(ImageRequest request, CancellationToken cancellationToken)
    {
        RequestCount++;
        LastRequest = request;
        return Answer(cancellationToken);
    }

    public static Image CreateImage(DateTimeOffset? capturedAt = null) =>
        new() { Data = new byte[] { 1, 2, 3 }, ContentType = "image/jpeg", CapturedAt = capturedAt };
}
