using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests.LiveVideo;

/// <summary>A camera with live video, which no test opens because the script of the player does not run.</summary>
[InterceptorSubject]
public partial class TestLiveCamera : ICamera, IVideoStreamProvider, IMonitoredService, ITitleProvider
{
    public partial Image? LatestImage { get; set; }

    public partial ServiceStatus Status { get; set; }

    public partial string? StatusMessage { get; set; }

    public string Title => "Garden";

    public Task<Image?> CaptureImageAsync(CancellationToken cancellationToken) => Task.FromResult(LatestImage);

    public Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
