using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Modbus;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// A vendor register block at a fixed address, read like a SunSpec model without ID and length registers. Its points
/// become read-only dynamic properties once it is attached.
/// </summary>
[InterceptorSubject]
public partial class SunSpecBlock : IModbusBaseAddressProvider, IModbusUnitIdProvider, IModbusGuardProvider, ITitleProvider
{
    // A field rather than a property, so it does not show up as a registry property.
    private readonly SunSpecBlockDefinition _definition;

    // Discovery state, only touched by the discovery on the source's thread.
    private bool _hasProperties;

    internal SunSpecBlock(string name, SunSpecBlockDefinition definition, int baseAddress, byte unitId)
    {
        _definition = definition;
        Name = name;
        BaseAddress = baseAddress;
        UnitId = unitId;
        State = SunSpecBlockState.Pending;
        StateMessage = null;
    }

    /// <summary>Gets the configured name, which is the key of this block in its unit.</summary>
    public string Name { get; }

    /// <summary>Gets the name of the block definition.</summary>
    public string DefinitionName => _definition.Name;

    /// <inheritdoc />
    public int BaseAddress { get; }

    /// <inheritdoc />
    public byte UnitId { get; }

    /// <inheritdoc />
    /// <remarks>Imposes nothing while the block has no register properties, which is the case until it is Active.</remarks>
    public ModbusGuard? Guard => _definition.Guard is { } guard ? ModbusGuard.NotZero(guard) : null;

    /// <inheritdoc />
    public string Title => $"{_definition.Label ?? _definition.Name} 0x{BaseAddress:X4}";

    /// <summary>Gets whether the block is read.</summary>
    [State(IsDiscrete = true)]
    public partial SunSpecBlockState State { get; internal set; }

    /// <summary>Gets why the block is not read, or <c>null</c>.</summary>
    [State]
    public partial string? StateMessage { get; internal set; }

    internal SunSpecBlockDefinition GetDefinition() => _definition;

    /// <summary>
    /// Adds the point properties once the block is attached to a subject graph with a registry.
    /// </summary>
    /// <exception cref="InvalidOperationException">The block is not attached to a subject graph with a registry.</exception>
    internal void EnsureProperties()
    {
        if (!_hasProperties)
        {
            SunSpecBlockProperties.AddProperties(this);
            _hasProperties = true;
        }
    }
}
