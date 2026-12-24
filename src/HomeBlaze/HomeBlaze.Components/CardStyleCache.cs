namespace HomeBlaze.Components;

/// <summary>
/// Keeps the style of one card for its last <see cref="Card.Height"/>, <see cref="Card.AspectRatio"/>,
/// <see cref="Card.Color"/> and <see cref="Card.TextColor"/>, so that a render with the same values does not build the
/// style again. Not thread-safe: one per component.
/// </summary>
internal sealed class CardStyleCache
{
    private bool _hasStyle;
    private int? _height;
    private string? _aspectRatio;
    private string? _color;
    private string? _textColor;
    private string? _style;
    private string? _error;

    /// <summary>
    /// Gets the size style of <see cref="CardSize.GetStyle"/>, the background of <paramref name="color"/> and the text
    /// color of <paramref name="textColor"/>, rebuilt only when a value changed. A color that
    /// <see cref="ValueColor.TryParse"/> does not take, and a text color that refers to a theme text variable, is an error.
    /// </summary>
    public string? GetStyle(int? height, string? aspectRatio, string? color, string? textColor, out string? error)
    {
        if (!_hasStyle ||
            height != _height ||
            !string.Equals(aspectRatio, _aspectRatio, StringComparison.Ordinal) ||
            !string.Equals(color, _color, StringComparison.Ordinal) ||
            !string.Equals(textColor, _textColor, StringComparison.Ordinal))
        {
            _style = BuildStyle(height, aspectRatio, color, textColor, out _error);
            _height = height;
            _aspectRatio = aspectRatio;
            _color = color;
            _textColor = textColor;
            _hasStyle = true;
        }

        error = _error;
        return _style;
    }

    private static string? BuildStyle(int? height, string? aspectRatio, string? color, string? textColor, out string? error)
    {
        var style = CardSize.GetStyle(height, aspectRatio, out error);
        if (error is not null)
        {
            return null;
        }

        if (!ValueColor.TryParse(color, out var valueColor))
        {
            error = ValueColor.GetError(color);
            return null;
        }

        // The style redefines the theme text variables, so a text color that refers to one of them would refer to itself.
        if (!ValueColor.TryParse(textColor, out var textValueColor) ||
            textValueColor.Css?.Contains("--mud-palette-text-", StringComparison.Ordinal) == true)
        {
            error = ValueColor.GetError(textColor);
            return null;
        }

        if (ValueColor.GetFill(valueColor) is { } background)
        {
            style = Append(style, $"background-color: {background}");
        }

        if (ValueColor.GetFill(textValueColor) is { } text)
        {
            // The card paper takes the primary variable as its color; MudBlazor draws the subtitle with the secondary one.
            style = Append(style, $"--mud-palette-text-primary: {text}; --mud-palette-text-secondary: color-mix(in srgb, {text} 75%, transparent)");
        }

        return style;
    }

    private static string Append(string? style, string declarations) =>
        style is null ? declarations : $"{style}; {declarations}";
}
