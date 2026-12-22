using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Host.Services.Tests.Navigation.Models;

[InterceptorSubject]
public partial class NavigationTestParent
{
    public partial NavigationTestPage? First { get; set; }

    public partial NavigationTestPage? Second { get; set; }

    public partial NavigationTestFolder? Folder { get; set; }
}
