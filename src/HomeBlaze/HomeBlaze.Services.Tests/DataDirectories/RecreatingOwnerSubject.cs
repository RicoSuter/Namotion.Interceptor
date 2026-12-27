using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

[InterceptorSubject]
public partial class RecreatingOwnerSubject : IDataDirectoryOwner
{
    [Configuration]
    public partial string? DataDirectoryId { get; set; }

    [Configuration(RecreateOnChange = true)]
    public partial string? Address { get; set; }
}
