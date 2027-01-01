using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Shows an image source in full screen to the person who asks for it. The user interface implements it.
/// </summary>
public interface ICameraViewer
{
    /// <summary>
    /// Shows the source, with its live video or an image that is refreshed, until the person closes the view.
    /// </summary>
    /// <param name="source">A camera or any other image source.</param>
    /// <param name="title">What the view calls the source, or null or an empty text for the title of the source.</param>
    /// <param name="cancellationToken">Closes the view when it is canceled.</param>
    /// <returns>A task that completes when the view is closed.</returns>
    /// <exception cref="InvalidOperationException">The person may not see the source.</exception>
    Task ShowAsync(IImageProvider source, string? title, CancellationToken cancellationToken);
}
