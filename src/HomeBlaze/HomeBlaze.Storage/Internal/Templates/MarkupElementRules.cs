using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>
/// The elements a <see cref="MarkupTemplateReader"/> knows, and where a browser keeps them as written. A browser moves or
/// closes an element that stands in the wrong place, and a template would not.
/// </summary>
internal static partial class MarkupElementRules
{
    public const string ForeignObject = "foreignObject";

    // The elements that can hold a value, in their text, their attributes or their content. These close an open paragraph.
    private static readonly FrozenSet<string> BlockElements = FrozenSet.Create(
        "address", "article", "aside", "blockquote", "center", "dd", "details", "div", "dl", "dt", "figcaption", "figure",
        "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "section", "summary",
        "table", "ul");

    // These can hold a value and keep the paragraph open, or stand only where none is open, such as a table cell.
    private static readonly FrozenSet<string> OtherElements = FrozenSet.Create(
        "a", "abbr", "b", "bdi", "bdo", "caption", "cite", "code", "data", "del", "dfn", "em", "font", "i", "ins", "kbd",
        "label", "mark", "meter", "progress", "q", "s", "samp", "small", "span", "strong", "sub", "sup", "tbody", "td",
        "tfoot", "th", "thead", "time", "tr", "u", "var");

    // The elements that stay as written but hold no value: the browser, the user or a script changes their state or content,
    // such as the picture that replaces a missing one or a drawn Mermaid diagram.
    private static readonly FrozenSet<string> StaticElements = FrozenSet.Create(
        "area", "audio", "br", "button", "canvas", "col", "colgroup", "img", "input", "map", "picture", "pre", "source",
        "style", "track", "video", "wbr");

    // In the case that SVG needs, which a browser corrects only while it reads markup.
    private static readonly FrozenSet<string> SvgElements = FrozenSet.Create(
        "a", "animate", "animateMotion", "animateTransform", "circle", "clipPath", "defs", "desc", "ellipse", "feBlend",
        "feColorMatrix", "feComponentTransfer", "feComposite", "feConvolveMatrix", "feDiffuseLighting", "feDisplacementMap",
        "feDistantLight", "feDropShadow", "feFlood", "feFuncA", "feFuncB", "feFuncG", "feFuncR", "feGaussianBlur", "feImage",
        "feMerge", "feMergeNode", "feMorphology", "feOffset", "fePointLight", "feSpecularLighting", "feSpotLight", "feTile",
        "feTurbulence", "filter", ForeignObject, "g", "image", "line", "linearGradient", "marker", "mask", "mpath", "path",
        "pattern", "polygon", "polyline", "radialGradient", "rect", "set", "stop", "style", "svg", "switch", "symbol", "text",
        "textPath", "title", "tspan", "use");

    // The attributes of SVG with upper case letters, by their name in lower case.
    private static readonly FrozenDictionary<string, string> SvgAttributes = new[]
    {
        "attributeName", "attributeType", "baseFrequency", "baseProfile", "calcMode", "clipPathUnits", "diffuseConstant",
        "edgeMode", "filterUnits", "glyphRef", "gradientTransform", "gradientUnits", "kernelMatrix", "kernelUnitLength",
        "keyPoints", "keySplines", "keyTimes", "lengthAdjust", "limitingConeAngle", "markerHeight", "markerUnits", "markerWidth",
        "maskContentUnits", "maskUnits", "numOctaves", "pathLength", "patternContentUnits", "patternTransform", "patternUnits",
        "pointsAtX", "pointsAtY", "pointsAtZ", "preserveAlpha", "preserveAspectRatio", "primitiveUnits", "refX", "refY",
        "repeatCount", "repeatDur", "requiredExtensions", "requiredFeatures", "specularConstant", "specularExponent",
        "spreadMethod", "startOffset", "stdDeviation", "stitchTiles", "surfaceScale", "systemLanguage", "tableValues", "targetX",
        "targetY", "textLength", "viewBox", "viewTarget", "xChannelSelector", "yChannelSelector", "zoomAndPan"
    }.ToFrozenDictionary(static name => name.ToLowerInvariant());

    /// <summary>Gets whether the element is known, so that a browser builds it as written where it can stand.</summary>
    public static bool IsKnown(string name, bool isSvg) =>
        isSvg ? SvgElements.Contains(name) : CanHoldValue(name, isSvg) || StaticElements.Contains(name) || IsCustomElement(name);

    /// <summary>Gets whether a known element can have a value in its attributes or its content.</summary>
    public static bool CanHoldValue(string name, bool isSvg) =>
        isSvg ? name != "style" : name == "svg" || BlockElements.Contains(name) || OtherElements.Contains(name);

    /// <summary>Gets whether only elements that belong to it, white space and comments can stand in the element.</summary>
    public static bool HoldsOnlyItsParts(string? name) => name is "table" or "colgroup" or "thead" or "tbody" or "tfoot" or "tr";

    /// <summary>Gets whether an element can stand directly in the element, which is null at the top.</summary>
    public static bool CanStandIn(string name, string? parent, bool isSvg) => name switch
    {
        _ when parent is "style" => false,
        _ when isSvg => parent is not ("title" or "desc"),
        "li" => parent is "ul" or "ol",
        "dt" or "dd" => parent is "dl",
        "caption" or "colgroup" or "thead" or "tbody" or "tfoot" => parent is "table",
        "col" => parent is "colgroup",
        "tr" => parent is "thead" or "tbody" or "tfoot",
        "td" or "th" => parent is "tr",
        _ => !HoldsOnlyItsParts(parent) && !(IsHeading(name) && IsHeading(parent))
    };

    /// <summary>Gets whether the HTML element closes an open paragraph.</summary>
    public static bool ClosesParagraph(string name) => name == "pre" || BlockElements.Contains(name);

    /// <summary>
    /// Gets whether an attribute set by its name is the one that a browser reads from the markup, and only data: a browser
    /// corrects the case of SVG attributes and puts some in a namespace, and an event attribute is a script.
    /// </summary>
    public static bool CanSetAttribute(string name, bool isSvg)
    {
        if (!SettableAttributeName().IsMatch(name))
        {
            return false;
        }

        var lowerCaseName = name.ToLowerInvariant();
        return !isSvg || name == SvgAttributes.GetValueOrDefault(lowerCaseName, lowerCaseName);
    }

    // A browser can refuse to set an attribute with another name, although it reads it from markup. The one name with a colon
    // declares only the prefix, which nothing reads in a document.
    [GeneratedRegex("^(?:xmlns:xlink|(?![oO][nN]|[iI][sS]$)[A-Za-z][A-Za-z0-9_.-]*)$")]
    private static partial Regex SettableAttributeName();

    private static bool IsHeading(string? name) => name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    private static bool IsCustomElement(string name) =>
        name.Contains('-') && char.IsAsciiLetterLower(name[0]) && !name.Any(char.IsAsciiLetterUpper) &&
        name is not ("annotation-xml" or "font-face" or "color-profile" or "missing-glyph");
}
