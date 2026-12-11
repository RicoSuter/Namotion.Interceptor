namespace Namotion.Interceptor.Modbus;

/// <summary>
/// A condition on the raw registers of one register property that the values it guards depend on.
/// </summary>
/// <param name="PropertyName">The name of the mapped register property, on the subject providing the guard.</param>
/// <param name="ExpectedValue">The integer the registers must equal, or <c>null</c> when they must not be all zero.</param>
public readonly record struct ModbusGuard(string PropertyName, long? ExpectedValue)
{
    /// <summary>
    /// Creates a guard that passes while the property equals <paramref name="expectedValue"/>.
    /// The property must have an integer data type (U16, S16, U32, S32, U64 or S64).
    /// </summary>
    public static ModbusGuard Equal(string propertyName, long expectedValue) => new(propertyName, expectedValue);

    /// <summary>
    /// Creates a guard that passes while the raw registers of the property are not all zero.
    /// </summary>
    public static ModbusGuard NotZero(string propertyName) => new(propertyName, null);
}
