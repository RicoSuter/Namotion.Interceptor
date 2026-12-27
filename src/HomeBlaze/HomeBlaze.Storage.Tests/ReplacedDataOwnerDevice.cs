using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// A <see cref="DataOwnerDevice"/> of another type, so that a file that changes to it replaces the instance instead of
/// updating it in place.
/// </summary>
[InterceptorSubject]
public partial class ReplacedDataOwnerDevice : DataOwnerDevice;
