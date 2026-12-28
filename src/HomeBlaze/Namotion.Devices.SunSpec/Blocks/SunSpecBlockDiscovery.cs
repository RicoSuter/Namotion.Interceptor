using Microsoft.Extensions.Logging;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Creates the configured blocks of each unit during discovery, probes them once per discovery and excludes those
/// that are not read.
/// </summary>
internal static class SunSpecBlockDiscovery
{
    /// <summary>
    /// Sets the blocks of <paramref name="unit"/> to its configured blocks, keeping block subjects whose definition and
    /// address did not change.
    /// </summary>
    public static void UpdateBlocks(
        SunSpecUnit unit, IReadOnlyList<SunSpecBlockConfiguration> configurations, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
    {
        var next = new Dictionary<string, SunSpecBlock>(StringComparer.Ordinal);
        foreach (var configuration in configurations.Where(configuration => configuration.UnitId == unit.UnitId))
        {
            var definition = definitions[configuration.Definition];
            next[configuration.Name] = unit.Blocks.TryGetValue(configuration.Name, out var existing) &&
                                       ReferenceEquals(existing.GetDefinition(), definition) &&
                                       existing.BaseAddress == configuration.Address
                ? existing
                : new SunSpecBlock(configuration.Name, definition, configuration.Address, unit.UnitId);
        }

        var isSame = next.Count == unit.Blocks.Count && next.All(pair => unit.Blocks.TryGetValue(pair.Key, out var block) && ReferenceEquals(block, pair.Value));
        if (!isSame)
        {
            // Collections are replaced, never mutated.
            unit.Blocks = next;
        }
    }

    /// <summary>
    /// Reads each block that is neither switched off nor overlapping the chain once, with exactly the requests polling
    /// uses, and adds the properties of the blocks that answered. A rejected block, or one answered with a reply that
    /// does not fit the request, is switched off; a block the device
    /// does not answer, or whose read loses the connection, is switched off and the failure is rethrown, because the
    /// connection is unusable after it. Blocks switched off stay so in <paramref name="terminalStates"/>, so they are
    /// not read again. A block that is not read has no properties, or, when it was read by an earlier discovery, its
    /// properties are excluded and set to null.
    /// </summary>
    /// <exception cref="TimeoutException">The device did not answer a block.</exception>
    /// <exception cref="IOException">The connection failed otherwise while reading a block.</exception>
    public static async Task ProbeAsync(
        IEnumerable<SunSpecUnit> units, Dictionary<(byte UnitId, string Name), SunSpecBlockState> terminalStates,
        ModbusDiscoveryContext context, int maximumGap, ILogger logger, CancellationToken cancellationToken)
    {
        foreach (var unit in units)
        {
            var (chainStart, chainEnd) = GetChainRange(unit);
            foreach (var block in unit.Blocks.Values)
            {
                var key = (unit.UnitId, block.Name);
                if (terminalStates.TryGetValue(key, out var terminalState))
                {
                    SetState(block, terminalState);
                }
                else if (IsNearChain(block, chainStart, chainEnd, maximumGap))
                {
                    SetState(block, SunSpecBlockState.Overlapping);
                    logger.LogWarning("SunSpec block {Name} at {Address} overlaps the model chain of unit {UnitId} or is within {MaximumGap} registers of it and is not read.", block.Name, block.BaseAddress, unit.UnitId, maximumGap);
                }
                else
                {
                    await ProbeBlockAsync(block, key, terminalStates, context, maximumGap, logger, cancellationToken).ConfigureAwait(false);
                }

                if (block.State == SunSpecBlockState.Active)
                {
                    block.EnsureProperties();
                }
                else
                {
                    ExcludeAndClear(block, context);
                }
            }
        }
    }

    /// <summary>
    /// Gets the entries of <paramref name="states"/> whose block has the same validated configuration and the same
    /// definition instance in the next source as in the previous one, so a changed block is probed again while a
    /// switched off block that did not change is not. Returns <paramref name="states"/> itself when all are kept.
    /// </summary>
    public static Dictionary<(byte UnitId, string Name), SunSpecBlockState> KeepUnchangedStates(
        Dictionary<(byte UnitId, string Name), SunSpecBlockState> states,
        IReadOnlyList<SunSpecBlockConfiguration> previousConfigurations, IReadOnlyDictionary<string, SunSpecBlockDefinition> previousDefinitions,
        IReadOnlyList<SunSpecBlockConfiguration> configurations, IReadOnlyDictionary<string, SunSpecBlockDefinition> definitions)
    {
        var kept = states.Where(pair => IsUnchanged(pair.Key.Name)).ToDictionary(pair => pair.Key, pair => pair.Value);
        return kept.Count == states.Count ? states : kept;

        // Block names are unique across units, and the configurations carry their effective unit ID.
        bool IsUnchanged(string name)
            => FindByName(previousConfigurations, name) is { } previous &&
               FindByName(configurations, name) is { } next &&
               previous == next &&
               ReferenceEquals(previousDefinitions[previous.Definition], definitions[next.Definition]);
    }

    /// <summary>
    /// Gets a message naming the blocks that are not read, or <c>null</c> when all are read.
    /// </summary>
    public static string? GetStatusMessage(IEnumerable<SunSpecUnit> units)
    {
        var messages = units.SelectMany(unit => unit.Blocks.Values)
            .Where(block => block.State != SunSpecBlockState.Active && block.StateMessage is not null)
            .Select(block => $"{block.Name} (0x{block.BaseAddress:X4}): {block.StateMessage}")
            .ToArray();
        return messages.Length == 0 ? null : string.Join("; ", messages);
    }

    private static SunSpecBlockConfiguration? FindByName(IReadOnlyList<SunSpecBlockConfiguration> configurations, string name)
    {
        foreach (var configuration in configurations)
        {
            if (configuration.Name == name)
            {
                return configuration;
            }
        }

        return null;
    }

    private static async Task ProbeBlockAsync(
        SunSpecBlock block, (byte UnitId, string Name) key, Dictionary<(byte UnitId, string Name), SunSpecBlockState> terminalStates,
        ModbusDiscoveryContext context, int maximumGap, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            var state = await ReadOnceAsync(block, context, maximumGap, cancellationToken).ConfigureAwait(false);
            if (state == SunSpecBlockState.Rejected)
            {
                terminalStates[key] = state;
                logger.LogWarning(
                    "SunSpec block {Name} at {Address} of unit {UnitId} was rejected by the device and is not read again until its configuration or definition changes or the application restarts.",
                    block.Name, block.BaseAddress, block.UnitId);
            }
            else if (state == SunSpecBlockState.Malformed)
            {
                terminalStates[key] = state;
                logger.LogWarning(
                    "SunSpec block {Name} at {Address} of unit {UnitId} got a reply that does not fit its request; check its definition. It is not read again until its configuration or definition changes or the application restarts.",
                    block.Name, block.BaseAddress, block.UnitId);
            }

            SetState(block, state);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // ReadOnceAsync handles every exception response and every reply that does not fit, so this is a timeout or a
            // lost connection. Probing such a block again on the next connect could stall the device again.
            terminalStates[key] = SunSpecBlockState.NotAnswered;
            SetState(block, SunSpecBlockState.NotAnswered);
            ExcludeAndClear(block, context);
            logger.LogError(exception,
                "The SunSpec device stopped answering while reading block {Name} at {Address} of unit {UnitId}. It may not answer Modbus until Modbus is switched off and on in the installer app or the device restarts. The block is not read again until its configuration or definition changes or the application restarts; remove the block to avoid reading it after a restart.",
                block.Name, block.BaseAddress, block.UnitId);

            var message = $"The device stopped answering while reading SunSpec block {block.Name} at {block.BaseAddress} of unit {block.UnitId}.";
            Exception wrapped = exception is TimeoutException
                ? new TimeoutException(message, exception)
                : new IOException(message, exception);
            throw wrapped;
        }
    }

    // Reads the ranges polling reads, so a device that stalls on registers it does not have sees no request polling would not send.
    private static async Task<SunSpecBlockState> ReadOnceAsync(SunSpecBlock block, ModbusDiscoveryContext context, int maximumGap, CancellationToken cancellationToken)
    {
        var hasAnswered = false;
        foreach (var (offset, count) in SunSpecBlockRanges.GetReadRanges(block.GetDefinition(), maximumGap))
        {
            try
            {
                await context.ReadHoldingRegistersAsync(block.BaseAddress + offset, count, block.UnitId, cancellationToken).ConfigureAwait(false);
                hasAnswered = true;
            }
            catch (ModbusResponseException exception) when (exception.IsPermanentRejection)
            {
                return SunSpecBlockState.Rejected;
            }
            catch (ModbusProtocolException)
            {
                // The reply was read in full, so the connection is still usable for the other blocks.
                return SunSpecBlockState.Malformed;
            }
            catch (ModbusResponseException)
            {
                // Busy or a gateway hiccup: polling skips failed reads per cycle, so one such read does not switch the
                // block off.
            }
        }

        // A block whose reads were all answered with busy or gateway errors is probed again at the next connect, so it
        // is never polled without having answered once.
        return hasAnswered ? SunSpecBlockState.Active : SunSpecBlockState.Pending;
    }

    private static void SetState(SunSpecBlock block, SunSpecBlockState state)
    {
        block.State = state;
        block.StateMessage = state switch
        {
            SunSpecBlockState.Rejected => "rejected by the device, not read",
            SunSpecBlockState.NotAnswered => "the device stopped answering while reading it; not read again until its configuration or definition changes or the application restarts, so remove it to avoid reading it after a restart. Switch Modbus off and on in the installer app if the device does not answer at all",
            SunSpecBlockState.Overlapping => "overlaps the SunSpec model chain or is too close to it, not read",
            SunSpecBlockState.Malformed => "the device answered with a reply that does not fit the request, not read",
            SunSpecBlockState.Pending => "the device answered with busy or gateway errors, probed again at the next discovery",
            _ => null
        };
    }

    // The poller merges reads of one unit across gaps of up to maximumGap registers, so a block that close to the chain
    // would be polled together with registers its probe did not read.
    private static bool IsNearChain(SunSpecBlock block, int chainStart, int chainEnd, int maximumGap)
        => chainEnd > chainStart &&
           SunSpecBlockRanges.IsWithinGap(block.BaseAddress, block.BaseAddress + block.GetDefinition().Length, chainStart, chainEnd, maximumGap);

    /// <summary>
    /// Gets the registers from the marker to the end model of the unit's chain, or (0, 0) without a chain.
    /// </summary>
    internal static (int Start, int End) GetChainRange(SunSpecUnit unit)
    {
        var models = unit.Devices.SelectMany(device => device.GetModels()).ToArray();
        if (unit.MarkerAddress is not { } marker || models.Length == 0)
        {
            return (0, 0);
        }

        // Points count from the ID register, so a model ends at BaseAddress + Length + 2; the end marker follows.
        return (marker, models.Max(model => model.BaseAddress + model.Length + 2) + 2);
    }

    // A block gets properties only once it answered, so only a block read by an earlier discovery has any to exclude.
    private static void ExcludeAndClear(SunSpecBlock block, ModbusDiscoveryContext context)
    {
        if (block.TryGetRegisteredSubject() is not { } registered)
        {
            return;
        }

        foreach (var property in registered.Properties.Where(property => property.ReflectionAttributes.OfType<ModbusRegisterAttribute>().Any()))
        {
            context.ExcludeProperty(property.Reference);
            property.Reference.SetValueFromSource(context.Source, null, null, null);
        }
    }
}
