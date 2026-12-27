using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

[InterceptorSubject]
public partial class OwnerSubject : IDataDirectoryOwner
{
    [Configuration]
    public partial string? DataDirectoryId { get; set; }
}
