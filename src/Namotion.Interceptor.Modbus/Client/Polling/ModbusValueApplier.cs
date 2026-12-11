using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Client.Polling;

/// <summary>
/// Applies the raw values a <see cref="ModbusPoller"/> read in one cycle to their properties. Not thread-safe: the
/// poller calls <see cref="MarkNullPending"/> while it reads and <see cref="ApplyChanges{TState}"/> after each read,
/// one cycle at a time.
/// </summary>
internal sealed class ModbusValueApplier
{
    private readonly ModbusRegisterBinding[] _bindings;
    private readonly (ModbusRegisterBinding Guard, long? ExpectedValue, ModbusRegisterBinding[] Bindings)[] _guards;

    // 0 when values that stay unread keep their last value.
    private readonly int _maximumUnreadCycles;
    private readonly ISubjectSource _source;
    private readonly ILogger _logger;
    private bool _hasPendingNulls;

    public ModbusValueApplier(ModbusRegisterBinding[] bindings, int? maximumUnreadCycles, ISubjectSource source, ILogger logger)
    {
        _bindings = bindings;
        _guards = bindings
            .Where(binding => binding.Guard is not null)
            .GroupBy(binding => (Guard: binding.Guard!, binding.GuardExpectedValue))
            .Select(group => (group.Key.Guard, group.Key.GuardExpectedValue, group.ToArray()))
            .ToArray();
        _maximumUnreadCycles = maximumUnreadCycles ?? 0;
        _source = source;
        _logger = logger;
    }

    /// <summary>
    /// Marks a binding that became unavailable, so the next <see cref="ApplyChanges{TState}"/> sets its property to
    /// <c>null</c> once.
    /// </summary>
    public void MarkNullPending(ModbusRegisterBinding binding)
    {
        binding.IsNullPending = true;
        _hasPendingNulls = true;
    }

    /// <summary>
    /// Applies the values of the cycle that changed, whose scale factor changed or that were asked to be reapplied, sets
    /// the values the connector holds at <c>null</c> to <c>null</c>, then remembers the current raw values. Skips the
    /// bindings whose property the source no longer owns.
    /// </summary>
    public void ApplyChanges<TState>(TState state, Action<TState, PropertyReference, object?> apply)
    {
        ApplyGuards(state, apply);
        DetectChanges();

        foreach (var binding in _bindings)
        {
            ApplyValue(state, apply, binding);
        }

        ApplyPendingNulls(state, apply);

        foreach (var binding in _bindings)
        {
            if (binding.HasCurrent)
            {
                binding.CurrentRaw.CopyTo(binding.LastRaw, 0);
                binding.HasLast = true;
                binding.UnreadCycleCount = 0;
            }
        }
    }

    /// <summary>
    /// Holds the values whose scale factor was not read this cycle, so none is scaled with an old scale factor, and
    /// sets <see cref="ModbusRegisterBinding.ChangedThisCycle"/>.
    /// </summary>
    private void DetectChanges()
    {
        // One pass suffices: the resolver rejects a scale factor that has a scale factor of its own, so the HasCurrent
        // of every scale factor is final before this loop.
        foreach (var binding in _bindings)
        {
            if (binding.ScaleFactor is { HasCurrent: false })
            {
                binding.HasCurrent = false;
            }

            binding.ChangedThisCycle = binding.HasCurrent &&
                (!binding.HasLast || !binding.CurrentRaw.AsSpan().SequenceEqual(binding.LastRaw));
        }
    }

    private void ApplyValue<TState>(TState state, Action<TState, PropertyReference, object?> apply, ModbusRegisterBinding binding)
    {
        if (binding.ScaleFactor is { HasCurrent: true } scaleFactor && IsNotAvailable(scaleFactor))
        {
            NullWhileScaleFactorIsNotAvailable(state, apply, binding, scaleFactor);
            return;
        }

        if (!binding.HasCurrent)
        {
            HoldUnreadValue(state, apply, binding);
            return;
        }

        if (!ConsumeApplyRequirement(binding) || !IsOwned(binding))
        {
            return;
        }

        object? value;
        try
        {
            value = binding.Reader(binding.CurrentRaw, GetScaleFactorExponent(binding.ScaleFactor));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Failed to convert Modbus mapping {Path}.", binding.Path);
            return;
        }

        apply(state, binding.Property, value);
    }

    /// <summary>
    /// Holds the values of a guard that was not read this cycle, and sets the values of a failing guard to <c>null</c>
    /// once. A failing value is treated as not read this cycle and forgets its last raw value, so it applies in full on
    /// the first cycle its guard passes again. A failing string keeps its last value and raw value instead.
    /// </summary>
    private void ApplyGuards<TState>(TState state, Action<TState, PropertyReference, object?> apply)
    {
        foreach (var (guard, expectedValue, bindings) in _guards)
        {
            if (!guard.HasCurrent)
            {
                foreach (var binding in bindings)
                {
                    binding.HasCurrent = false;
                }
            }
            else if (IsGuardPassing(guard, expectedValue))
            {
                foreach (var binding in bindings)
                {
                    binding.IsGuardNulled = false;
                }
            }
            else
            {
                NullGuardedValues(state, apply, expectedValue, bindings);
            }
        }
    }

    private void NullGuardedValues<TState>(
        TState state, Action<TState, PropertyReference, object?> apply, long? expectedValue, ModbusRegisterBinding[] bindings)
    {
        foreach (var binding in bindings)
        {
            // An equal guard is applied normally, so a reader sees which value failed it.
            if (expectedValue is not null && binding.IsGuardedBySelf)
            {
                continue;
            }

            binding.HasCurrent = false;

            // Strings are identity such as a serial number, which a device that is restarting may answer as zeros.
            if (binding.IsString)
            {
                continue;
            }

            binding.HasLast = false;

            // A local write while the guard fails is reverted to null, so it never looks like a device value.
            var isReapplyRequested = binding.ConsumeReapplyRequest();
            if (!binding.IsGuardNulled || isReapplyRequested)
            {
                binding.IsGuardNulled = true;
                ApplyNull(state, apply, binding);
            }
        }
    }

    private static bool IsGuardPassing(ModbusRegisterBinding guard, long? expectedValue)
    {
        var attribute = guard.Attribute;
        return expectedValue is { } expected
            ? ModbusRegisterCodec.ReadInteger(guard.CurrentRaw, attribute.DataType, attribute.WordOrder) == expected
            : guard.CurrentRaw.AsSpan().ContainsAnyExcept((byte)0);
    }

    /// <summary>
    /// Sets a value whose scale factor reads as Not Available to <c>null</c> on the cycle the scale factor became Not
    /// Available, and again after a local write, like an unimplemented point. The first available value of the scale
    /// factor is a change, which applies the value again in full.
    /// </summary>
    private void NullWhileScaleFactorIsNotAvailable<TState>(
        TState state, Action<TState, PropertyReference, object?> apply, ModbusRegisterBinding binding, ModbusRegisterBinding scaleFactor)
    {
        // A value that was not read keeps a local write until it is read, like any other value.
        var isReapplyRequested = binding.HasCurrent && binding.ConsumeReapplyRequest();
        if (scaleFactor.ChangedThisCycle || isReapplyRequested)
        {
            ApplyNull(state, apply, binding);
        }
    }

    // Call at most once per binding per cycle with a current value: it consumes the reapply request.
    private static bool ConsumeApplyRequirement(ModbusRegisterBinding binding)
    {
        var isReapplyRequested = binding.ConsumeReapplyRequest();
        return binding.ChangedThisCycle || isReapplyRequested || binding.ScaleFactor is { ChangedThisCycle: true };
    }

    /// <summary>
    /// Keeps the value of a binding without a current value this cycle, and sets it to <c>null</c> once it stayed
    /// unread for the configured maximum of cycles in a row, and again after a local write while it stays unread. It
    /// then forgets its last raw value, so it applies in full on its next cycle with a current value. A string, an
    /// unavailable binding and one nulled by its failing guard are left as they are.
    /// </summary>
    private void HoldUnreadValue<TState>(TState state, Action<TState, PropertyReference, object?> apply, ModbusRegisterBinding binding)
    {
        if (binding.ScaleFactor is { ChangedThisCycle: true })
        {
            // The applied value still uses the old scale factor, so the next read must apply even unchanged words.
            binding.HasLast = false;
        }

        if (_maximumUnreadCycles == 0 || binding.IsString || binding.IsUnavailable || binding.IsGuardNulled)
        {
            return;
        }

        if (binding.UnreadCycleCount == _maximumUnreadCycles)
        {
            // A local write while the value stays unread is reverted to null, so it never looks like a device value.
            if (binding.ConsumeReapplyRequest())
            {
                ApplyNull(state, apply, binding);
            }

            return;
        }

        binding.UnreadCycleCount++;
        if (binding.UnreadCycleCount == _maximumUnreadCycles)
        {
            binding.ConsumeReapplyRequest();
            binding.HasLast = false;
            ApplyNull(state, apply, binding);
        }
    }

    // Detaching a subject releases its claims while its bindings stay in the plan until the next connect.
    private bool IsOwned(ModbusRegisterBinding binding)
        => binding.Property.TryGetSource(out var owner) && ReferenceEquals(owner, _source);

    private void ApplyPendingNulls<TState>(TState state, Action<TState, PropertyReference, object?> apply)
    {
        if (!_hasPendingNulls)
        {
            return;
        }

        _hasPendingNulls = false;
        foreach (var binding in _bindings)
        {
            if (!binding.IsNullPending)
            {
                continue;
            }

            binding.IsNullPending = false;
            ApplyNull(state, apply, binding);
        }
    }

    private void ApplyNull<TState>(TState state, Action<TState, PropertyReference, object?> apply, ModbusRegisterBinding binding)
    {
        // A non-nullable property keeps its last value; the mapping documentation asks for nullable properties.
        if (IsOwned(binding) && ModbusValueConverters.IsNullable(binding.Property.Metadata.Type))
        {
            apply(state, binding.Property, null);
        }
    }

    private static bool IsNotAvailable(ModbusRegisterBinding binding)
    {
        var attribute = binding.Attribute;
        return ModbusRegisterCodec.IsNotAvailable(binding.CurrentRaw, attribute.DataType, attribute.WordOrder, attribute.NotAvailableValue);
    }

    private static int GetScaleFactorExponent(ModbusRegisterBinding? scaleFactor)
    {
        if (scaleFactor is null)
        {
            return 0;
        }

        Debug.Assert(scaleFactor.HasCurrent, "A value whose scale factor was not read this cycle is held.");
        var attribute = scaleFactor.Attribute;
        return (int)ModbusRegisterCodec.ReadInteger(scaleFactor.CurrentRaw, attribute.DataType, attribute.WordOrder);
    }
}
