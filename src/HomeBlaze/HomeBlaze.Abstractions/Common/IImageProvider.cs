using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Common;

/// <summary>
/// Implemented by subjects that provide an image on demand.
/// </summary>
[SubjectAbstraction]
[Description("Provides an image on demand.")]
public interface IImageProvider
{
    /// <summary>
    /// Gets a picture.
    /// </summary>
    /// <param name="request">The wanted picture. The picture can be larger than asked for when the source cannot scale.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The picture, or null when there is no picture right now. The picture can be an earlier one, whose
    /// <see cref="Image.CapturedAt"/> is then set. A placeholder is never returned.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Another attempt is of no use before something changes, for example because the source is not running. Any other
    /// exception is a failed attempt with a message for the user.
    /// </exception>
    Task<Image?> GetImageAsync(ImageRequest request, CancellationToken cancellationToken);
}
