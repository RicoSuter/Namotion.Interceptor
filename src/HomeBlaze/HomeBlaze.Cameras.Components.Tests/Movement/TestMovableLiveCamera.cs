using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Cameras.Components.Tests.Movement;

/// <summary>A movable camera with live video, which no test opens because the script of the player does not run.</summary>
[InterceptorSubject]
public partial class TestMovableLiveCamera : TestMovableCamera, IVideoStreamProvider
{
    public Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
