using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Samples;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// A configurable subject that holds other ones, whose type can be missing, and counts how often its configuration was
/// applied. It rejects a <see cref="Motor"/> or <see cref="NestingDevice"/> named <see cref="RejectedName"/>, and that
/// text as its password. A <see cref="Preset"/> fills the children that are empty.
/// </summary>
[InterceptorSubject]
public partial class NestingDevice : IConfigurable
{
    public const string RejectedName = "Rejected";

    private int _applyCount;

    [Configuration]
    public partial int Channel { get; set; }

    [Configuration]
    public partial string? Name { get; set; }

    [Configuration]
    public partial IInterceptorSubject? Child { get; set; }

    [Configuration]
    public partial IInterceptorSubject? OtherChild { get; set; }

    [Configuration]
    public partial Dictionary<string, IInterceptorSubject>? Items { get; set; }

    [Configuration(IsSecret = true)]
    public partial string? Password { get; set; }

    [Configuration]
    public partial string? Preset { get; set; }

    public int ApplyCount => _applyCount;

    partial void OnChildChanging(ref IInterceptorSubject? newValue, ref bool cancel) => ThrowIfRejected(newValue);

    partial void OnOtherChildChanging(ref IInterceptorSubject? newValue, ref bool cancel) => ThrowIfRejected(newValue);

    partial void OnPasswordChanging(ref string? newValue, ref bool cancel)
    {
        if (newValue == RejectedName)
        {
            throw new ArgumentException("The password is rejected.");
        }
    }

    partial void OnPresetChanged(string? newValue)
    {
        Child ??= new NestingDevice();
        OtherChild ??= new NestingDevice();
    }

    private static void ThrowIfRejected(IInterceptorSubject? child)
    {
        if (child is NestingDevice { Name: RejectedName } or Motor { Name: RejectedName })
        {
            throw new ArgumentException("The child is rejected.");
        }
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
    {
        _applyCount++;
        return Task.CompletedTask;
    }
}
