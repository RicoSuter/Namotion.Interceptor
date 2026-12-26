using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestDevice : ITitleProvider
{
    public partial string? Title { get; set; }

    public partial NavigationTestDevice? Child { get; set; }
}
