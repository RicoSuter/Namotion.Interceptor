using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>A root configuration with two data folder owners.</summary>
[InterceptorSubject]
public partial class DataFolderTestRoot : IConfigurable
{
    [Configuration]
    public partial DataFolderConsumer? Owner { get; set; }

    [Configuration]
    public partial DataFolderConsumer? Copy { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
