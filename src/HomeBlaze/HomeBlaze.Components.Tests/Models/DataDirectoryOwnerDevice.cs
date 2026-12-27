using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components.Tests.Models;

[InterceptorSubject]
public partial class DataDirectoryOwnerDevice : IDataDirectoryOwner
{
    [Configuration]
    public partial string? Label { get; set; }

    [Configuration]
    public partial string? DataDirectoryId { get; set; }
}
