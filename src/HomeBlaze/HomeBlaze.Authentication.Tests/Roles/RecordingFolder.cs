using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Authentication.Tests.Roles;

/// <summary>A folder that records the subjects whose configuration it is asked to write.</summary>
[InterceptorSubject]
public partial class RecordingFolder : IConfigurationWriter
{
    public RecordingFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    /// <summary>Whether a write succeeds.</summary>
    public bool IsWriting { get; set; } = true;

    /// <summary>The exception a write throws, none when null.</summary>
    public Exception? WriteException { get; set; }

    public List<IInterceptorSubject> Written { get; } = [];

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        Written.Add(subject);
        return WriteException is null ? Task.FromResult(IsWriting) : Task.FromException<bool>(WriteException);
    }
}
