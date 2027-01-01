using HomeBlaze.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Serialization;

/// <summary>A configurable subject that cannot be created: its constructor calls <see cref="Creating"/> and then throws.</summary>
[InterceptorSubject]
public partial class FailingChildSubject : IConfigurable
{
    public FailingChildSubject()
    {
        Creating?.Invoke();
        throw new InvalidOperationException("The port is in use.");
    }

    public static Action? Creating { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
