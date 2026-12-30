namespace HomeBlaze.Cameras.Components.Images;

/// <summary>
/// The answer of <see cref="CameraImageView.RefreshAsync"/> to its script.
/// </summary>
/// <param name="Id">Identifies the current picture within its view, 0 for none. <see cref="CameraImageView.GetPicture"/> returns its bytes.</param>
/// <param name="ContentType">The content type of the picture.</param>
/// <param name="Delay">The milliseconds after which the script asks again.</param>
public sealed record CameraImageUpdate(int Id, string? ContentType, int Delay);
