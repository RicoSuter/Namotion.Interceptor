using MudBlazor;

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
    private bool _isSized;
    private string? _error;

    /// <summary>
    /// Gets the style of the size of <see cref="CardSize.GetStyle"/> followed by the background of the color, or null for
    /// neither, built again only when one of the values changed. <paramref name="isSized"/> tells whether the style sets
    /// a size. A color that <see cref="ValueColor.TryParse"/> does not take is an error.
    /// </summary>
    public string? GetStyle(int? height, string? aspectRatio, string? color, out bool isSized, out string? error)
    {
        if (!_hasStyle ||
            height != _height ||
            !string.Equals(aspectRatio, _aspectRatio, StringComparison.Ordinal) ||
            !string.Equals(color, _color, StringComparison.Ordinal))
        {
            _style = BuildStyle(height, aspectRatio, color, out _isSized, out _error);
            _height = height;
            _aspectRatio = aspectRatio;
            _color = color;
            _hasStyle = true;
        }

        isSized = _isSized;
        error = _error;
        return _style;
    }

    private static string? BuildStyle(int? height, string? aspectRatio, string? color, out bool isSized, out string? error)
    {
        isSized = false;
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

        isSized = sizeStyle is not null;
        var background = GetBackground(valueColor);
        if (background is null)
        {
            return sizeStyle;
        }

        return sizeStyle is null ? $"background-color: {background}" : $"{sizeStyle}; background-color: {background}";
    }

    // Only the background is set, so the text keeps the text color of the theme.
    private static string? GetBackground(ValueColor color) => color.Css ?? color.Theme switch
    {
        Color.Default => null,
        Color.Surface => "var(--mud-palette-surface)",
        Color.Inherit => "inherit",
        Color.Transparent => "transparent",
        _ => ValueColor.GetPaletteName(color.Theme) is { } name ? $"var(--mud-palette-{name})" : null
    };
}
