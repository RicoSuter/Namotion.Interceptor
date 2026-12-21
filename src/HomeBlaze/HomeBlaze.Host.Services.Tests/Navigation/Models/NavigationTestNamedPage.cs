using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestNamedPage : ITitleProvider
{
    public partial string? Name { get; set; }

    public string? Title => Name;
}
