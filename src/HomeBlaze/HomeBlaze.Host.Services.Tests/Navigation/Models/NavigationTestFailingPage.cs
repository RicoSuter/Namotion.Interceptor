using HomeBlaze.Components.Abstractions.Pages;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

/// <summary>
/// A top bar page aligned right with the icon <c>Star</c>, whose icon, location and alignment throw while
/// <see cref="IsFailing"/> is set.
/// </summary>
[InterceptorSubject]
public partial class NavigationTestFailingPage : IPage
{
    public bool IsFailing { get; set; }

    public string? NavigationTitle => null;

    public string? NavigationIconName => IsFailing ? throw new InvalidOperationException("The icon cannot be read.") : "Star";

    public NavigationLocation PageLocation
        => IsFailing ? throw new InvalidOperationException("The location cannot be read.") : NavigationLocation.AppBar;

    public AppBarAlignment AppBarAlignment
        => IsFailing ? throw new InvalidOperationException("The alignment cannot be read.") : AppBarAlignment.Right;
}
