using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Cameras.Abstractions.Video;

/// <summary>
/// Implemented by subjects that provide live video.
/// </summary>
[SubjectAbstraction]
[Description("Provides live video.")]
public interface IVideoStreamProvider
{
    /// <summary>
    /// Opens the live video and returns when it runs. A failed attempt throws. Dispose the returned stream when nobody
    /// watches it anymore, because the source stays connected until then.
    /// </summary>
    /// <param name="request">The wanted video.</param>
    /// <param name="cancellationToken">Cancels the opening only.</param>
    Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken);
}
