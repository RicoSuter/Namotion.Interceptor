using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Serialization;

/// <summary>A configurable subject whose <see cref="Source"/> fills the <see cref="Child"/> when that is empty.</summary>
[InterceptorSubject]
public partial class SubjectWithFillingSetter : IConfigurable
{
    [Configuration]
    public partial IInterceptorSubject? Source { get; set; }

    [Configuration]
    public partial IInterceptorSubject? Child { get; set; }

    partial void OnSourceChanged(IInterceptorSubject? newValue) => Child ??= new ChildSubject();

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
