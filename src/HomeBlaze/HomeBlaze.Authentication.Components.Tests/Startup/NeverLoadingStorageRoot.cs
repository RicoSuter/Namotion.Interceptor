using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Components.Tests.Startup;

/// <summary>A root storage that never loads its files, so the startup waits for it forever.</summary>
[InterceptorSubject]
public partial class NeverLoadingStorageRoot : TestStorageRoot
{
    public override StorageStatus Status => StorageStatus.Initializing;
}
