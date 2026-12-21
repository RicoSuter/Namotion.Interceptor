using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestNamedPage : ITitleProvider
{
    public partial string? Name { get; set; }

    /// <summary>
    /// Gets or sets what the title getter runs after it read <see cref="Name"/>, so that a test can block or fail a build.
    /// </summary>
    public Action? TitleRead { get; set; }

    public string? Title
    {
        get
        {
            var name = Name;
            TitleRead?.Invoke();
            return name;
        }
    }
}
