using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>A sensor whose reading throws until <see cref="IsReadable"/> is set.</summary>
[InterceptorSubject]
public partial class TestThrowingReading : IConfigurable
{
    public bool IsReadable { get; set; }

    [State]
    public string Reading => IsReadable ? "Read" : throw new InvalidOperationException("cannot be read");

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
