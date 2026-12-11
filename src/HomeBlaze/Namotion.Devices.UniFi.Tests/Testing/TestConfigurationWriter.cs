using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi.Tests.Testing;

[InterceptorSubject]
public partial class TestConfigurationWriter : IConfigurationWriter
{
    private int _writeCount;

    public int WriteCount => Volatile.Read(ref _writeCount);

    public partial UniFiConsole? Console { get; set; }

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _writeCount);
        return Task.FromResult(true);
    }
}
