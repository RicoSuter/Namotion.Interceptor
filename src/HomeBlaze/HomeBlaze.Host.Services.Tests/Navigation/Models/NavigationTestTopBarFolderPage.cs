using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestTopBarFolderPage : IPage
{
    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public string? NavigationTitle => null;

    public string? NavigationIconName => null;

    public NavigationLocation PageLocation { get; init; } = NavigationLocation.AppBar;

    public AppBarAlignment AppBarAlignment => AppBarAlignment.Left;

    public NavigationTestTopBarFolderPage()
    {
        Children = new();
    }
}
