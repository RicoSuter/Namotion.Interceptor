using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components;

/// <summary>
/// A titled card that wraps page content.
/// </summary>
[Category("Dashboard")]
[Description("A titled card that wraps page content")]
[DisplayName("Card")]
[SubjectIcon("WebAsset")]
[PageLayout]
[InterceptorSubject]
public partial class Card : IConfigurable, ITitleProvider
{
    public Card()
    {
        Outlined = true;
        Elevation = 2;
    }

    /// <summary>
    /// Title shown at the top of the card. It can show values with expressions between double braces, such as <c>{{ ../Pump/Status }}</c>; a card has no <c>Path</c>, so the expressions take paths from the page only.
    /// </summary>
    [Configuration]
    [TextTemplate]
    public partial string? Title { get; set; }

    /// <summary>
    /// Smaller line shown under the title. It can show values with expressions between double braces, such as <c>{{ ../Pump/Status }}</c>; a card has no <c>Path</c>, so the expressions take paths from the page only.
    /// </summary>
    [Configuration]
    [TextTemplate]
    public partial string? Subtitle { get; set; }

    /// <summary>
    /// Name of the icon shown next to the title, for example "Thermostat".
    /// </summary>
    [Configuration]
    public partial string? Icon { get; set; }

    /// <summary>
    /// Colour of the icon.
    /// </summary>
    [Configuration]
    public partial MudBlazor.Color IconColor { get; set; }

    /// <summary>
    /// Where the title leads to. Written like a link in the text of a page: relative to the page,
    /// a route of the application, or a web address. It has no effect on a card without a title.
    /// </summary>
    [Configuration]
    [LinkAddress]
    public partial string? Href { get; set; }

    /// <summary>
    /// Whether the card has a border instead of a shadow. This is the default, and <c>false</c> gives a card with a shadow, see <see cref="Elevation"/>.
    /// </summary>
    [Configuration]
    public partial bool Outlined { get; set; }

    /// <summary>
    /// Depth of the shadow of a card that is not outlined, from 0 for none. An outlined card has no shadow.
    /// </summary>
    [Configuration]
    public partial int Elevation { get; set; }

    /// <summary>
    /// Background color of the card: a theme color with alpha like <c>Success 15%</c>, a theme color like <c>Warning</c>,
    /// or a CSS color like <c>#ffffff80</c>; another value is a widget argument error. The text keeps the text color of
    /// the theme unless <see cref="TextColor"/> is set.
    /// </summary>
    [Configuration]
    public partial string? Color { get; set; }

    /// <summary>
    /// Text color of the title, the subtitle and the content that uses the text color of the theme, in the forms of
    /// <see cref="Color"/>, with the subtitle a little lighter; another value, and a variable of the theme text colors,
    /// is a widget argument error. Without it, or with a color that does not fill like <c>Surface</c>, the text keeps
    /// the text color of the theme. Content that draws its own surface, such as a tile or a table, takes it too.
    /// </summary>
    [Configuration]
    public partial string? TextColor { get; set; }

    /// <summary>
    /// Address of a picture shown between the header and the body. Written like <see cref="Href"/>.
    /// </summary>
    [Configuration]
    [MediaAddress]
    public partial string? Image { get; set; }

    /// <summary>
    /// Height of the whole card in pixels, above 0; 0 or less is a widget argument error. Without it the card is as high as
    /// its content. Wins over <see cref="AspectRatio"/>.
    /// </summary>
    [Configuration]
    public partial int? Height { get; set; }

    /// <summary>
    /// Width and height in the form <c>W:H</c>, for example <c>4:3</c>, so that the height of the card follows its width.
    /// </summary>
    [Configuration]
    public partial string? AspectRatio { get; set; }

    /// <summary>
    /// The body of the card.
    /// </summary>
    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    /// <summary>
    /// Content shown at the right end of the header.
    /// </summary>
    [Slot]
    public partial IInterceptorSubject? HeaderRight { get; set; }

    /// <summary>
    /// Content shown below a divider at the bottom of the card.
    /// </summary>
    [Slot]
    public partial IInterceptorSubject? Footer { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
