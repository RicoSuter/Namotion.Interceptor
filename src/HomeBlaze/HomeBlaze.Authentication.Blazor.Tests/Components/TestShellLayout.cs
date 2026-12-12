using HomeBlaze.Components.Abstractions.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using MudBlazor;

namespace HomeBlaze.Authentication.Blazor.Tests.Components;

/// <summary>A layout like the main layout, which marks whether it renders only its frame.</summary>
public sealed class TestShellLayout : LayoutComponentBase
{
    [CascadingParameter(Name = LayoutFrame.CascadingValueName)]
    private bool IsFrameOnly { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<MudPopoverProvider>(0);
        builder.CloseComponent();
        builder.OpenComponent<MudDialogProvider>(1);
        builder.CloseComponent();
        builder.OpenElement(2, "div");
        builder.AddAttribute(3, "data-testid", "shell");
        builder.AddAttribute(4, "data-frame-only", IsFrameOnly ? "true" : "false");
        builder.AddContent(5, Body);
        builder.CloseElement();
    }
}
