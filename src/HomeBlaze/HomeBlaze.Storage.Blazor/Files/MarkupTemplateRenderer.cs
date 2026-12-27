using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Storage.Internal.Templates;
using Microsoft.AspNetCore.Components.Rendering;

namespace HomeBlaze.Storage.Blazor.Files;

/// <summary>Renders a <see cref="MarkupTemplate"/> with the current values of its expressions.</summary>
internal static class MarkupTemplateRenderer
{
    /// <summary>Adds the frames of the template to a render, which records the values it reads.</summary>
    public static void Render(RenderTreeBuilder builder, MarkupTemplate template, ITimeZoneDisplay? timeZone)
    {
        // The frames are the same on every render, so Blazor compares each text and attribute with its own of the render before.
        foreach (var frame in template.Frames)
        {
            switch (frame.Kind)
            {
                case MarkupTemplateFrameKind.Markup:
                    builder.AddMarkupContent(0, frame.Text);
                    break;

                case MarkupTemplateFrameKind.Value:
                    builder.AddContent(1, template.GetText(frame, timeZone));
                    break;

                case MarkupTemplateFrameKind.OpenElement:
                    builder.OpenElement(2, frame.Text!);
                    break;

                case MarkupTemplateFrameKind.Attribute:
                    builder.AddAttribute(3, frame.Text!, template.GetText(frame, timeZone));
                    break;

                case MarkupTemplateFrameKind.CloseElement:
                    builder.CloseElement();
                    break;
            }
        }
    }
}
