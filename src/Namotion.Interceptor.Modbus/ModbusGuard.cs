namespace Namotion.Interceptor.Modbus;

/// <summary>
/// A condition on the raw registers of one register property that the values it guards depend on.
/// </summary>
/// <remarks>Created with <see cref="Equal"/> or <see cref="NotZero"/>.</remarks>
public readonly record struct ModbusGuard
{
    private ModbusGuard(string propertyName, long? expectedValue)
    {
        PropertyName = propertyName;
        ExpectedValue = expectedValue;
    }

    /// <summary>
    /// Gets the name of the mapped register property, on the subject providing the guard.
    /// </summary>
    public string PropertyName { get; }

    /// <summary>
    /// Gets the integer the registers must equal, or <c>null</c> when they must not be all zero.
    /// </summary>
    public long? ExpectedValue { get; }

    /// <summary>
    /// Creates a guard that passes while the property equals <paramref name="expectedValue"/>.
    /// The property must have an integer data type (U16, S16, U32, S32, U64 or S64) that can hold the value.
    /// </summary>
    public static ModbusGuard Equal(string propertyName, long expectedValue) => new(propertyName, expectedValue);

    /// <summary>
    /// Creates a guard that passes while the raw registers of the property are not all zero.
    /// </summary>
    public static ModbusGuard NotZero(string propertyName) => new(propertyName, null);
}
