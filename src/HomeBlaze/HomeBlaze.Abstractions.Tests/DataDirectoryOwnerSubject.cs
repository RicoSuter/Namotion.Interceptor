using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Abstractions.Tests;

[InterceptorSubject]
public partial class DataDirectoryOwnerSubject : IDataDirectoryOwner
{
    [Configuration]
    public partial string? DataDirectoryId { get; set; }
}
