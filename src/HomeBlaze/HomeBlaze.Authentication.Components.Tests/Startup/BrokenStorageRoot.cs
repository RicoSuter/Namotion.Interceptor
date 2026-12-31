using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Components.Tests.Startup;

/// <summary>A root storage whose status cannot be read, so adding the Authorization subject fails unexpectedly.</summary>
[InterceptorSubject]
public partial class BrokenStorageRoot : TestStorageRoot
{
    public override StorageStatus Status => throw new InvalidOperationException("The storage is broken.");
}
