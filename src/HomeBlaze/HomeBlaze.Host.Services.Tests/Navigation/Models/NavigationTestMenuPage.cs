using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestMenuPage : IPage
{
    public string? NavigationTitle { get; init; }

    public string? NavigationIconName => "Lightbulb";

    public NavigationLocation PageLocation => NavigationLocation.AppBar;

    public AppBarAlignment AppBarAlignment { get; init; } = AppBarAlignment.Menu;
}
