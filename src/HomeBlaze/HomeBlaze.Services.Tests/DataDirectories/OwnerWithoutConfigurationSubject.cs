using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

[InterceptorSubject]
public partial class OwnerWithoutConfigurationSubject : IDataDirectoryOwner
{
    public partial string? DataDirectoryId { get; set; }
}
