using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Modbus.Client.Transport;
using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Client.Polling;

/// <summary>
/// Runs the read cycle of one connection. Not thread-safe except <see cref="RequestReapply"/>: the source calls
/// <see cref="ReadAsync"/> and <see cref="ApplyChanges{TState}"/> strictly one after another.
/// </summary>
internal sealed class ModbusPoller
{
    private const int MismatchWarningThreshold = 3;

    private readonly ModbusRegisterBinding[] _bindings;
    private readonly (ModbusRegisterBinding Guard, long? ExpectedValue, ModbusRegisterBinding[] Bindings)[] _guards;
    private readonly Dictionary<PropertyReference, ModbusRegisterBinding> _bindingsByProperty;
    private readonly int _maximumRegisterGap;

    // 0 when values that stay unread keep their last value.
    private readonly int _maximumUnreadCycles;
    private readonly ISubjectSource _source;
    private readonly ModbusPollingMetrics _metrics;
    private readonly ILogger _logger;
    private bool _hasPendingNulls;

    // Keyed by the registers a batch spans rather than by batch instance, so a replan does not log a still failing
    // batch again. The value is the request that failed, which for a batch of several requests is one of them; the
    // recovery log names that same request on purpose, so the failure and recovery lines pair up.
    private readonly Dictionary<(byte UnitId, ModbusAddressSpace AddressSpace, int StartAddress, int Count), (int StartAddress, int Count)> _failingBatches = [];
    private ModbusReadBatch[] _batches;

    // Set by a failing request of a batch of several requests, so the failure and recovery logs can name that request.
    private (int StartAddress, int Count) _failedSplitRequest;

    public ModbusPoller(
        IReadOnlyCollection<ModbusRegisterBinding> bindings, int maximumRegisterGap, int? maximumUnreadCycles,
        ISubjectSource source, ModbusPollingMetrics metrics, ILogger logger)
    {
        _bindings = bindings.ToArray();
        _bindingsByProperty = _bindings.ToDictionary(binding => binding.Property, PropertyReference.Comparer);
        _guards = _bindings
            .Where(binding => binding.Guard is not null)
            .GroupBy(binding => (Guard: binding.Guard!, binding.GuardExpectedValue))
            .Select(group => (group.Key.Guard, group.Key.GuardExpectedValue, group.ToArray()))
            .ToArray();
        _maximumRegisterGap = maximumRegisterGap;
        _maximumUnreadCycles = maximumUnreadCycles ?? 0;
        _source = source;
        _metrics = metrics;
        _logger = logger;
        _batches = ModbusReadPlanner.Plan(_bindings, maximumRegisterGap);
        RequestCount = CountRequests(_batches);
        _metrics.SetPlan(RequestCount, unavailablePropertyCount: 0);
    }

    public IReadOnlyList<ModbusRegisterBinding> Bindings => _bindings;

    public IReadOnlyList<ModbusReadBatch> Batches => _batches;

    /// <summary>
    /// Gets the number of planned read requests per cycle, not counting the confirming reads of changed bindings larger
    /// than one request.
    /// </summary>
    public int RequestCount { get; private set; }

    /// <summary>
    /// Gets the path of a mapped property, or its name when this poller does not map it.
    /// </summary>
    public string GetPath(PropertyReference property)
        => _bindingsByProperty.TryGetValue(property, out var binding) ? binding.Path : property.Name;

    public void RequestReapply(PropertyReference property)
    {
        if (_bindingsByProperty.TryGetValue(property, out var binding))
        {
            binding.RequestReapply();
        }
    }

    /// <summary>
    /// Reads every batch into the bindings' current raw buffers. Modbus exception responses are handled here;
    /// any other exception means the connection is lost and propagates.
    /// </summary>
    public async Task ReadAsync(IModbusRegisterReader reader, CancellationToken cancellationToken)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        foreach (var binding in _bindings)
        {
            binding.HasCurrent = false;
        }

        var isReplanRequired = false;
        var hasReadData = false;
        foreach (var batch in _batches)
        {
            try
            {
                if (batch.RequestCount == 1)
                {
                    var data = await reader.ReadAsync(batch.UnitId, batch.AddressSpace, batch.StartAddress, batch.Count, cancellationToken).ConfigureAwait(false);

                    // The reader may hand out a pooled buffer that its next read overwrites, so copy before reading on.
                    CopyToBindings(batch, data.Span);
                }
                else
                {
                    await ReadSplitBindingAsync(reader, batch, cancellationToken).ConfigureAwait(false);
                }

                hasReadData = true;

                if (_failingBatches.Count > 0 && _failingBatches.Remove(GetKey(batch), out var failedRequest))
                {
                    _logger.LogInformation(
                        "Modbus read of {Count} {AddressSpace} from {Address} (unit {UnitId}) succeeds again.",
                        failedRequest.Count, batch.AddressSpace, failedRequest.StartAddress, batch.UnitId);
                }
            }
            catch (ModbusResponseException exception) when (exception.IsPermanentRejection)
            {
                _metrics.RecordFailedRequest();
                _failingBatches.Remove(GetKey(batch));
                hasReadData |= await HandlePermanentRejectionAsync(reader, batch, exception, cancellationToken).ConfigureAwait(false);
                isReplanRequired = true;
            }
            catch (ModbusResponseException exception)
            {
                // Skipped for this cycle only: its values keep their last value and the plan stays as it is.
                _metrics.RecordFailedRequest();
                LogFailedRequestOnce(GetKey(batch), GetFailedRequest(batch), batch.Bindings[0].Path, exception);
            }
        }

        if (isReplanRequired)
        {
            MarkDependentsOfUnavailableBindings();
            var availableBindings = _bindings.Where(binding => !binding.IsUnavailable).ToArray();
            _batches = ModbusReadPlanner.Plan(availableBindings, _maximumRegisterGap);
            RequestCount = CountRequests(_batches);
            _metrics.SetPlan(RequestCount, _bindings.Length - availableBindings.Length);
        }

        _metrics.RecordPoll(Stopwatch.GetElapsedTime(startTimestamp), DateTimeOffset.UtcNow, hasReadData);
    }

    /// <summary>
    /// Applies the bindings whose raw value changed, whose scale factor changed, or that were asked to be reapplied,
    /// then remembers the current raw values. Skips the bindings whose property the source no longer owns. A binding
    /// whose guard or scale factor was not read this cycle is held, and one whose guard failed (except a string, which is
    /// held) or whose scale factor reads as its Not Available value is set to <c>null</c>. A binding held for the
    /// configured maximum of unread cycles in a row is set to <c>null</c> too, except a string.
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
        if (binding.HasCurrent)
        {
            binding.UnreadCycleCount = 0;
        }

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

    /// <summary>
    /// Reads the single binding of a batch larger than one request in consecutive requests. Modbus cannot read them
    /// atomically, so a value that differs from the last one is read a second time in the same cycle and only becomes
    /// current when both reads agree; otherwise the binding keeps its value and is read again next cycle. A failed
    /// request propagates and leaves the binding without a current value.
    /// </summary>
    private async Task ReadSplitBindingAsync(IModbusRegisterReader reader, ModbusReadBatch batch, CancellationToken cancellationToken)
    {
        Debug.Assert(batch.Bindings.Length == 1, "A batch of several requests holds exactly one binding.");
        var binding = batch.Bindings[0];
        var current = binding.CurrentRaw;
        (int StartAddress, int Count) request = default;
        try
        {
            for (var index = 0; index < batch.RequestCount; index++)
            {
                request = batch.GetRequest(index);
                var data = await reader.ReadAsync(batch.UnitId, batch.AddressSpace, request.StartAddress, request.Count, cancellationToken).ConfigureAwait(false);
                data.Span[..(request.Count * 2)].CopyTo(current.AsSpan((request.StartAddress - binding.Address) * 2));
            }

            if (binding.HasLast && current.AsSpan().SequenceEqual(binding.LastRaw))
            {
                MarkConfirmed(binding);
                return;
            }

            for (var index = 0; index < batch.RequestCount; index++)
            {
                request = batch.GetRequest(index);
                var data = await reader.ReadAsync(batch.UnitId, batch.AddressSpace, request.StartAddress, request.Count, cancellationToken).ConfigureAwait(false);
                if (!data.Span[..(request.Count * 2)].SequenceEqual(current.AsSpan((request.StartAddress - binding.Address) * 2, request.Count * 2)))
                {
                    RecordMismatch(binding);
                    return;
                }
            }
        }
        catch (ModbusResponseException)
        {
            _failedSplitRequest = request;
            throw;
        }

        MarkConfirmed(binding);
    }

    private static void MarkConfirmed(ModbusRegisterBinding binding)
    {
        binding.HasCurrent = true;
        binding.ConsecutiveMismatchCount = 0;
    }

    /// <summary>
    /// Logs a warning once the two reads of a binding disagreed in <see cref="MismatchWarningThreshold"/> cycles in a row,
    /// and again only after a value was confirmed in between.
    /// </summary>
    private void RecordMismatch(ModbusRegisterBinding binding)
    {
        // Saturates at the threshold, so the warning is logged once per streak.
        if (binding.ConsecutiveMismatchCount < MismatchWarningThreshold)
        {
            binding.ConsecutiveMismatchCount++;
            if (binding.ConsecutiveMismatchCount == MismatchWarningThreshold)
            {
                _logger.LogWarning(
                    "Modbus mapping {Path} ({AddressSpace} {Address} to {LastAddress}, unit {UnitId}) changed between its two reads in {CycleCount} cycles in a row and keeps its previous value until two reads agree.",
                    binding.Path, binding.AddressSpace, binding.Address, binding.Address + binding.Count - 1, binding.UnitId, MismatchWarningThreshold);
                return;
            }
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Modbus mapping {Path} changed while it was read; it is read again next cycle.", binding.Path);
        }
    }

    /// <summary>
    /// Marks the binding of a rejected single-binding batch unavailable, or reads the bindings of a larger one one by one.
    /// Returns whether any binding was read.
    /// </summary>
    private Task<bool> HandlePermanentRejectionAsync(
        IModbusRegisterReader reader, ModbusReadBatch batch, ModbusResponseException exception, CancellationToken cancellationToken)
    {
        if (batch.Bindings.Length == 1)
        {
            MarkUnavailable(batch.Bindings[0], exception);
            return Task.FromResult(false);
        }

        return ReadIndividuallyAsync(reader, batch, exception, cancellationToken);
    }

    /// <summary>
    /// Reads the bindings of a rejected batch one by one and isolates them until the next connect.
    /// Returns whether any binding was read.
    /// </summary>
    private async Task<bool> ReadIndividuallyAsync(
        IModbusRegisterReader reader, ModbusReadBatch batch, ModbusResponseException batchException, CancellationToken cancellationToken)
    {
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(batchException,
                "Modbus read of {Count} {AddressSpace} from {Address} (unit {UnitId}) was rejected; reading its mappings one by one from now on.",
                batch.Count, batch.AddressSpace, batch.StartAddress, batch.UnitId);
        }

        var hasReadData = false;
        foreach (var binding in batch.Bindings)
        {
            // Even when every binding reads fine alone (a rejected gap register, or a device rejecting
            // block-crossing reads), merging them again would fail and re-read one by one every cycle.
            binding.IsIsolated = true;
            try
            {
                var data = await reader.ReadAsync(binding.UnitId, binding.AddressSpace, binding.Address, binding.Count, cancellationToken).ConfigureAwait(false);
                CopyToBinding(binding, data.Span, binding.Address);
                hasReadData = true;
            }
            catch (ModbusResponseException exception) when (exception.IsPermanentRejection)
            {
                MarkUnavailable(binding, exception);
            }
            catch (ModbusResponseException exception)
            {
                // Keyed like the request of its own this binding gets from the next cycle on.
                LogFailedRequestOnce(
                    (binding.UnitId, binding.AddressSpace, binding.Address, binding.Count), (binding.Address, binding.Count), binding.Path, exception);
            }
        }

        return hasReadData;
    }

    private void MarkDependentsOfUnavailableBindings()
    {
        foreach (var binding in _bindings)
        {
            if (binding.IsUnavailable)
            {
                MarkDependentsUnavailable(binding, binding);
            }
        }
    }

    /// <summary>
    /// Marks every binding scaled or guarded by <paramref name="dependency"/>, directly or through another binding,
    /// unavailable too, so none keeps a value that is never updated again.
    /// </summary>
    private void MarkDependentsUnavailable(ModbusRegisterBinding dependency, ModbusRegisterBinding rejected)
    {
        foreach (var binding in _bindings)
        {
            if (!binding.IsUnavailable && (ReferenceEquals(binding.ScaleFactor, dependency) || ReferenceEquals(binding.Guard, dependency)))
            {
                binding.IsUnavailable = true;
                binding.IsNullPending = true;
                _hasPendingNulls = true;
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug(
                        "Modbus mapping {Path} is not read again until the next connect, because it depends on the rejected mapping {RejectedPath}.",
                        binding.Path, rejected.Path);
                }

                MarkDependentsUnavailable(binding, rejected);
            }
        }
    }

    private void MarkUnavailable(ModbusRegisterBinding binding, ModbusResponseException exception)
    {
        binding.IsUnavailable = true;
        binding.IsNullPending = true;
        _hasPendingNulls = true;
        _logger.LogWarning(exception,
            "Modbus mapping {Path} ({AddressSpace} {Address}, unit {UnitId}) was rejected with exception code {ExceptionCode} and is not read again until the next connect.",
            binding.Path, binding.AddressSpace, binding.Address, binding.UnitId, exception.ExceptionCode);
    }

    /// <summary>
    /// Logs a failed request once per batch until the batch succeeds again.
    /// </summary>
    private void LogFailedRequestOnce(
        (byte UnitId, ModbusAddressSpace AddressSpace, int StartAddress, int Count) key, (int StartAddress, int Count) request,
        string firstPath, ModbusResponseException exception)
    {
        if (_failingBatches.TryAdd(key, request))
        {
            _logger.LogWarning(exception,
                "Modbus read of {Count} {AddressSpace} from {Address} (unit {UnitId}, first mapping {Path}) failed with exception code {ExceptionCode}.",
                request.Count, key.AddressSpace, request.StartAddress, key.UnitId, firstPath, exception.ExceptionCode);
        }
    }

    private static int CountRequests(ModbusReadBatch[] batches)
    {
        var count = 0;
        foreach (var batch in batches)
        {
            count += batch.RequestCount;
        }

        return count;
    }

    private (int StartAddress, int Count) GetFailedRequest(ModbusReadBatch batch)
        => batch.RequestCount == 1 ? (batch.StartAddress, batch.Count) : _failedSplitRequest;

    private static (byte UnitId, ModbusAddressSpace AddressSpace, int StartAddress, int Count) GetKey(ModbusReadBatch batch)
        => (batch.UnitId, batch.AddressSpace, batch.StartAddress, batch.Count);

    private static void CopyToBindings(ModbusReadBatch batch, ReadOnlySpan<byte> data)
    {
        foreach (var binding in batch.Bindings)
        {
            CopyToBinding(binding, data, batch.StartAddress);
        }
    }

    private static void CopyToBinding(ModbusRegisterBinding binding, ReadOnlySpan<byte> data, int startAddress)
    {
        var offset = binding.Address - startAddress;
        if (binding.IsBitSpace)
        {
            binding.CurrentRaw[0] = (byte)((data[offset / 8] >> (offset % 8)) & 1);
        }
        else
        {
            data.Slice(offset * 2, binding.CurrentRaw.Length).CopyTo(binding.CurrentRaw);
        }

        binding.HasCurrent = true;
    }
}
