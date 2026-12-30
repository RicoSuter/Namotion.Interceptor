using Microsoft.JSInterop;

namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// The answer of <see cref="CameraImageView.RefreshAsync"/> to its script.
/// </summary>
/// <param name="Id">Identifies the current picture within its view, 0 for none.</param>
/// <param name="Data">The bytes of the picture, or null when there is none or the browser shows it already.</param>
/// <param name="ContentType">The content type of the picture.</param>
/// <param name="Delay">The milliseconds after which the script asks again.</param>
public sealed record CameraImageUpdate(int Id, DotNetStreamReference? Data, string? ContentType, int Delay);
