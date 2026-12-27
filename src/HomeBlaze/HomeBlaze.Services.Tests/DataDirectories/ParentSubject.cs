using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>A subject that holds children by name, to attach and detach owners in a test graph.</summary>
[InterceptorSubject]
public partial class ParentSubject
{
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public ParentSubject()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }
}
