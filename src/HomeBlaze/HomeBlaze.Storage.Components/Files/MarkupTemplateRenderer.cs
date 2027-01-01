using System.Collections.Immutable;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Internal.Templates;
using Microsoft.AspNetCore.Components.Rendering;

namespace HomeBlaze.Storage.Components.Files;

/// <summary>Renders the frames of a block with the current values of its expressions.</summary>
internal static class MarkupTemplateRenderer
{
    /// <summary>Adds the frames to a render, which records the values it reads.</summary>
    public static void Render(
        RenderTreeBuilder builder, ImmutableArray<MarkupTemplateFrame> frames, ITimeZoneDisplay? timeZone,
        IUserPermissions permissions, MarkdownPathValues values)
    {
        // The frames are the same on every render, so Blazor compares each text and attribute with its own of the render before.
        foreach (var frame in frames)
        {
            switch (frame.Kind)
            {
                case MarkupTemplateFrameKind.Markup:
                    builder.AddMarkupContent(0, frame.Name);
                    break;

                case MarkupTemplateFrameKind.Value:
                    builder.AddContent(1, frame.GetText(timeZone, permissions, values));
                    break;

                case MarkupTemplateFrameKind.OpenElement:
                    builder.OpenElement(2, frame.Name!);
                    builder.SetKey(frame.Key);
                    break;

                case MarkupTemplateFrameKind.Attribute:
                    builder.AddAttribute(3, frame.Name!, frame.GetText(timeZone, permissions, values));
                    break;

                case MarkupTemplateFrameKind.CloseElement:
                    builder.CloseElement();
                    break;
            }
        }
    }
}
