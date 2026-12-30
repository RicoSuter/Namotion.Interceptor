namespace Namotion.Interceptor.Modbus;

/// <summary>
/// Names the guard register of the mappings of this subject and of its children without a guard of their own.
/// </summary>
/// <remarks>Read when the connector builds its read plan on connect. A guard property excluded at discovery while the properties it guards stay mapped fails the connect.</remarks>
public interface IModbusGuardProvider
{
    /// <summary>
    /// Gets the guard of this subject's mappings and of its children without a guard of their own, or <c>null</c> to use
    /// the guard of the nearest parent that has one (none when no parent has one).
    /// The named property must be a mapped register property of this subject, else the connect fails with a
    /// <see cref="ModbusConfigurationException"/> (only checked when this subject or a child has mapped properties).
    /// </summary>
    ModbusGuard? Guard { get; }
}
