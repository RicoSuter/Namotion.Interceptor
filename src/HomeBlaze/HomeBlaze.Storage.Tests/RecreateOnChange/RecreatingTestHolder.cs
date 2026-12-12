using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests.RecreateOnChange;

[InterceptorSubject]
public partial class RecreatingTestHolder : IConfigurable
{
    public RecreatingTestHolder()
    {
        Name = string.Empty;
    }

    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial RecreatingTestLeaf? Child { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
