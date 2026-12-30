namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// The answer of <see cref="CameraImageView.RefreshAsync"/> to its script.
/// </summary>
/// <param name="Id">Identifies the current picture within its view, 0 for none.</param>
/// <param name="Data">
/// The bytes of the picture, or null when there is none or the browser shows it already. Can be the array of the picture itself,
/// so it must not be changed. Not a stream, because a browser that stalls for 10 seconds before it fetches one loses its circuit.
/// </param>
/// <param name="ContentType">The content type of the picture.</param>
/// <param name="Delay">The milliseconds after which the script asks again.</param>
public sealed record CameraImageUpdate(int Id, byte[]? Data, string? ContentType, int Delay);
