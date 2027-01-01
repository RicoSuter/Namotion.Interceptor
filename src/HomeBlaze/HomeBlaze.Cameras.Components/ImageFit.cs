namespace HomeBlaze.Cameras.Components;

/// <summary>
/// How a picture fills a place of another shape.
/// </summary>
public enum ImageFit
{
    /// <summary>The picture fills the place, and its edges that do not fit are cut off.</summary>
    Crop,

    /// <summary>The whole picture shows, with bars beside or above and below it.</summary>
    Whole,

    /// <summary>The whole picture fills the place and is distorted.</summary>
    Stretch
}
