using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestTopBarPage : IPage
{
    public string? NavigationTitle => null;

    public string? NavigationIconName => null;

    public NavigationLocation PageLocation => NavigationLocation.AppBar;

    public AppBarAlignment AppBarAlignment { get; init; }
}
