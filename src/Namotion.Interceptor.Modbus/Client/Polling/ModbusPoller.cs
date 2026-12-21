using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Modbus.Client.Transport;
using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Client.Polling;

/// <summary>
/// Runs the read cycle of one connection and hands the values it read to a <see cref="ModbusValueApplier"/>. Not
/// thread-safe except <see cref="RequestReapply"/>: the source calls <see cref="ReadAsync"/> and
/// <see cref="ApplyChanges{TState}"/> strictly one after another.
/// </summary>
internal sealed class ModbusPoller
{
    private const int MismatchWarningThreshold = 3;

    private readonly ModbusRegisterBinding[] _bindings;
    private readonly Dictionary<PropertyReference, ModbusRegisterBinding> _bindingsByProperty;
    private readonly int _maximumRegisterGap;
    private readonly ModbusValueApplier _applier;
    private readonly ModbusPollingMetrics _metrics;
    private readonly ILogger _logger;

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
        _maximumRegisterGap = maximumRegisterGap;
        _applier = new ModbusValueApplier(_bindings, maximumUnreadCycles, source, logger);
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
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    public async ValueTask ReadAsync(IModbusRegisterReader reader, CancellationToken cancellationToken)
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

    /// <inheritdoc cref="ModbusValueApplier.ApplyChanges{TState}"/>
    public void ApplyChanges<TState>(TState state, Action<TState, PropertyReference, object?> apply)
        => _applier.ApplyChanges(state, apply);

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
                _applier.MarkNullPending(binding);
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
        _applier.MarkNullPending(binding);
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
