namespace HomeBlaze.Components;

/// <summary>
/// Keeps the style of one card for its last <see cref="Card.Height"/>, <see cref="Card.AspectRatio"/> and
/// <see cref="Card.Color"/>, so that a render with the same values does not build the style again. Not thread-safe:
/// one per component.
/// </summary>
internal sealed class CardStyleCache
{
    private bool _hasStyle;
    private int? _height;
    private string? _aspectRatio;
    private string? _color;
    private string? _style;
    private string? _error;

    /// <summary>
    /// Gets the size style of <see cref="CardSize.GetStyle"/> and the background of <paramref name="color"/>, rebuilt
    /// only when a value changed. A color that <see cref="ValueColor.TryParse"/> does not take is an error.
    /// </summary>
    public string? GetStyle(int? height, string? aspectRatio, string? color, out string? error)
    {
        if (!_hasStyle ||
            height != _height ||
            !string.Equals(aspectRatio, _aspectRatio, StringComparison.Ordinal) ||
            !string.Equals(color, _color, StringComparison.Ordinal))
        {
            _style = BuildStyle(height, aspectRatio, color, out _error);
            _height = height;
            _aspectRatio = aspectRatio;
            _color = color;
            _hasStyle = true;
        }

        error = _error;
        return _style;
    }

    private static string? BuildStyle(int? height, string? aspectRatio, string? color, out string? error)
    {
        var sizeStyle = CardSize.GetStyle(height, aspectRatio, out error);
        if (error is not null)
        {
            return null;
        }

        if (!ValueColor.TryParse(color, out var valueColor))
        {
            error = ValueColor.GetError(color);
            return null;
        }

        if (ValueColor.GetFill(valueColor) is not { } background)
        {
            return sizeStyle;
        }

        return sizeStyle is null ? $"background-color: {background}" : $"{sizeStyle}; background-color: {background}";
    }
}
