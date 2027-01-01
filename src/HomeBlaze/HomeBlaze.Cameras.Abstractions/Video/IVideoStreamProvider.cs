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
    /// Opens the live video and returns when it runs. Dispose the returned stream when nobody
    /// watches it anymore, because the source stays connected until then.
    /// </summary>
    /// <param name="request">The wanted video.</param>
    /// <param name="cancellationToken">Cancels the opening only.</param>
    /// <exception cref="InvalidOperationException">The source is not running or not configured, so another attempt is of no use before that changes.</exception>
    /// <exception cref="Exception">Any other exception is a failed attempt, with a message for the user. The next one can succeed.</exception>
    Task<IVideoStream> OpenVideoStreamAsync(VideoStreamRequest request, CancellationToken cancellationToken);
}
