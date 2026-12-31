using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Components.Tests.Startup;

/// <summary>A root storage that failed to load its files, so the startup waits for it.</summary>
[InterceptorSubject]
public partial class FailedStorageRoot : TestStorageRoot
{
    public override StorageStatus Status => StorageStatus.Error;
}
