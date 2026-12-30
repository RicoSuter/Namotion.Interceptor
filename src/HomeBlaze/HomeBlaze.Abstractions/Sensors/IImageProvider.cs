using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Abstractions.Sensors;

/// <summary>
/// Implemented by subjects that provide an image on demand.
/// </summary>
[SubjectAbstraction]
[Description("Provides an image on demand.")]
public interface IImageProvider
{
    /// <summary>
    /// Gets a picture. A failed attempt throws.
    /// </summary>
    /// <param name="request">The wanted picture. The picture can be larger than asked for when the source cannot scale.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The picture, or null when there is no picture right now. The picture can be a recent one, and
    /// <see cref="Image.CapturedAt"/> says so. A placeholder is never returned.
    /// </returns>
    Task<Image?> GetImageAsync(ImageRequest request, CancellationToken cancellationToken);
}
