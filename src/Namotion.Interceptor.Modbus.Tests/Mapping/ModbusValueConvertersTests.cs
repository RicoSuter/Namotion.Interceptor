using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Tests.Mapping;

public class ModbusValueConvertersTests
{
    private enum Mode : ushort
    {
        Off = 0,
        On = 1
    }

    [Flags]
    private enum Features : ushort
    {
        None = 0,
        First = 1,
        Second = 2
    }

    private enum Direction : short
    {
        Reverse = -2,
        Forward = 1
    }

    private enum Offset : long
    {
        Negative = -2,
        Positive = 2
    }

    private enum Marker : ulong
    {
        Low = 1,
        High = 0x8000000000000001
    }

    private static object? Convert(ModbusRegisterAttribute attribute, Type propertyType, byte[] raw, int exponent = 0)
        => ModbusValueConverters.Create(attribute, propertyType, "Test.Property", hasDynamicScale: attribute.ScaleFactorProperty is not null)(raw, exponent);

    [Fact]
    public void WhenScalingIntoDecimal_ThenResultIsExact()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S16) { Scale = 0.1 }, typeof(decimal?), [0x00, 0xEA]);

        // Assert
        Assert.Equal(23.4m, value);
    }

    [Fact]
    public void WhenScalingNegativeIntoDouble_ThenSignIsKept()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S16) { Scale = 0.5 }, typeof(double), [0xFF, 0xFE]);

        // Assert
        Assert.Equal(-1.0, value);
    }

    [Theory]
    [InlineData(-2, 1.23)]
    [InlineData(0, 123)]
    [InlineData(1, 1230)]
    public void WhenUsingDynamicScaleFactor_ThenPowerOfTenIsApplied(int exponent, double expected)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { ScaleFactorProperty = "Factor" },
            typeof(decimal?), [0x00, 0x7B], exponent);

        // Assert
        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void WhenUsingNegativeDynamicScaleFactorIntoDouble_ThenResultHasNoBinaryRoundingError()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { ScaleFactorProperty = "Factor" },
            typeof(double?), [0x00, 0x03], exponent: -1);

        // Assert
        Assert.Equal(0.3, value);
    }

    [Theory]
    [InlineData(-2, 1.23f)]
    [InlineData(1, 1230f)]
    public void WhenUsingDynamicScaleFactorIntoFloat_ThenPowerOfTenIsApplied(int exponent, float expected)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { ScaleFactorProperty = "Factor" },
            typeof(float?), [0x00, 0x7B], exponent);

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(ModbusDataType.S16, new byte[] { 0x00, 0xEA }, 23.4f)]
    [InlineData(ModbusDataType.F32, new byte[] { 0x40, 0x20, 0x00, 0x00 }, 0.25f)]
    public void WhenScalingIntoFloat_ThenStaticScaleIsApplied(ModbusDataType dataType, byte[] raw, float expected)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, dataType) { Scale = 0.1 }, typeof(float), raw);

        // Assert
        Assert.Equal(expected, value);
    }

    [Fact]
    public void WhenIntegerTargetsFloat_ThenValueIsConverted()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(float), [0x01, 0x02]);

        // Assert
        Assert.Equal(258f, value);
    }

    [Theory]
    [InlineData(typeof(Mode?))]
    [InlineData(typeof(bool?))]
    public void WhenRawMatchesNotAvailableValueForEnumOrBool_ThenNullIsReturned(Type propertyType)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { NotAvailableValue = ModbusNotAvailableValue.UnsignedMaximum },
            propertyType, [0xFF, 0xFF]);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenTargetIsEnum_ThenRawValueMapsToMember()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(Mode?), [0x00, 0x01]);

        // Assert
        Assert.Equal(Mode.On, value);
    }

    [Fact]
    public void WhenTargetIsFlagsEnum_ThenBitsArePassedThrough()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(Features), [0x00, 0x03]);

        // Assert
        Assert.Equal(Features.First | Features.Second, value);
    }

    [Fact]
    public void WhenTargetIsBoolFromRegister_ThenNonZeroIsTrue()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(bool?), [0x00, 0x02]);

        // Assert
        Assert.True(Assert.IsType<bool>(value));
    }

    [Fact]
    public void WhenDataTypeIsBoolean_ThenBitIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.Boolean) { AddressSpace = ModbusAddressSpace.Coil }, typeof(bool), [1]);

        // Assert
        Assert.True(Assert.IsType<bool>(value));
    }

    [Fact]
    public void WhenTargetIsIntegral_ThenValueIsConverted()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S32), typeof(long?), [0xFF, 0xFF, 0xFF, 0xFE]);

        // Assert
        Assert.Equal(-2L, value);
    }

    [Fact]
    public void WhenDataTypeIsF32_ThenFloatIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(float), [0x3F, 0xC0, 0x00, 0x00]);

        // Assert
        Assert.Equal(1.5f, value);
    }

    [Theory]
    [InlineData(new byte[] { 0x7F, 0xC0, 0x00, 0x00 })] // NaN
    [InlineData(new byte[] { 0x7F, 0x80, 0x00, 0x00 })] // +Infinity
    [InlineData(new byte[] { 0xFF, 0x80, 0x00, 0x00 })] // -Infinity
    [InlineData(new byte[] { 0x6F, 0x80, 0x00, 0x00 })] // 2^96
    [InlineData(new byte[] { 0xEF, 0x80, 0x00, 0x00 })] // -2^96
    public void WhenFloatIsOutsideDecimalRangeForNullableDecimal_ThenNullIsReturned(byte[] raw)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal?), raw);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenNaNFloatTargetsNonNullableDecimal_ThenOverflowExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<OverflowException>(() =>
            Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal), [0x7F, 0xC0, 0x00, 0x00]));
    }

    [Fact]
    public void WhenFloatTargetsDecimalWithStaticScale_ThenScaleIsApplied()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32) { Scale = 0.1 }, typeof(decimal), [0x3F, 0xC0, 0x00, 0x00]);

        // Assert
        Assert.Equal(0.15m, value);
    }

    [Fact]
    public void WhenFloatHasMoreThanSevenSignificantDigitsIntoDecimal_ThenValueIsExact()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal?), [0x4B, 0x80, 0x00, 0x00]);

        // Assert
        Assert.Equal(16777216m, value);
    }

    [Fact]
    public void WhenFloatHasMoreThanSevenSignificantDigitsIntoTimeSpan_ThenValueIsExact()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(TimeSpan?), [0x4B, 0x80, 0x00, 0x00]);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(16777216), value);
    }

    [Fact]
    public void WhenFloatIsNotExactInBinaryIntoDecimal_ThenShortestRoundTripValueIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal?), [0x43, 0x66, 0x19, 0x9A]);

        // Assert
        Assert.Equal(230.1m, value);
    }

    [Fact]
    public void WhenLargeFloatIntoDecimal_ThenShortestRoundTripValueIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal?), [0x60, 0xAD, 0x78, 0xEC]);

        // Assert
        Assert.Equal(100000000000000000000m, value);
    }

    [Fact]
    public void WhenInfiniteFloatTargetsNonNullableDecimal_ThenOverflowExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<OverflowException>(() =>
            Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(decimal), [0x7F, 0x80, 0x00, 0x00]));
    }

    [Theory]
    [InlineData(ModbusDataType.U16)]
    [InlineData(ModbusDataType.F32)]
    public void WhenStaticScaleIsOutsideDecimalRange_ThenConfigurationExceptionIsThrown(ModbusDataType dataType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(new ModbusRegisterAttribute(0, dataType) { Scale = 1e30 }, typeof(decimal?), "Test.Property", hasDynamicScale: false));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(-29)]
    [InlineData(int.MinValue)]
    public void WhenDynamicScaleExponentIsOutsideDecimalRange_ThenOverflowExceptionIsThrown(int exponent)
    {
        // Act & Assert
        Assert.Throws<OverflowException>(() =>
            Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { ScaleFactorProperty = "Factor" }, typeof(decimal?), [0x00, 0x7B], exponent));
    }

    [Fact]
    public void WhenEnumValueIsUndefined_ThenRawValueIsPassedThrough()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(Mode), [0x00, 0x05]);

        // Assert
        Assert.Equal((Mode)5, value);
    }

    [Theory]
    [InlineData(ModbusDataType.F32, typeof(float?))]
    [InlineData(ModbusDataType.Boolean, typeof(bool?))]
    [InlineData(ModbusDataType.String, typeof(string))]
    public void WhenNotAvailableValueIsUsedWithUnsupportedDataType_ThenConfigurationExceptionIsThrown(ModbusDataType dataType, Type propertyType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(
                new ModbusRegisterAttribute(0, dataType)
                {
                    Length = dataType == ModbusDataType.String ? 1 : 0,
                    NotAvailableValue = ModbusNotAvailableValue.SignedMaximum
                },
                propertyType, "Test.Property", hasDynamicScale: false));
    }

    [Fact]
    public void WhenNaNFloatTargetsDouble_ThenNaNIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(double), [0x7F, 0xC0, 0x00, 0x00]);

        // Assert
        Assert.Equal(double.NaN, value);
    }

    [Fact]
    public void WhenDataTypeIsString_ThenTextIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.String) { Length = 2 }, typeof(string), [(byte)'A', (byte)'B', 0, 0]);

        // Assert
        Assert.Equal("AB", value);
    }

    [Fact]
    public void WhenRawMatchesNotAvailableValue_ThenNullIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S16) { Scale = 0.1, NotAvailableValue = ModbusNotAvailableValue.SignedMaximum },
            typeof(decimal?), [0x7F, 0xFF]);

        // Assert
        Assert.Null(value);
    }

    [Theory]
    [InlineData(typeof(int))]
    [InlineData(typeof(Mode))]
    public void WhenScaledTargetIsIntegralOrEnum_ThenConfigurationExceptionIsThrown(Type propertyType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(new ModbusRegisterAttribute(0, ModbusDataType.U16) { Scale = 0.1 }, propertyType, "Test.Property", hasDynamicScale: false));
    }

    [Theory]
    [InlineData(ModbusDataType.U16, typeof(short))]
    [InlineData(ModbusDataType.S16, typeof(ushort))]
    [InlineData(ModbusDataType.U32, typeof(int))]
    [InlineData(ModbusDataType.S32, typeof(uint))]
    [InlineData(ModbusDataType.S16, typeof(uint))]
    [InlineData(ModbusDataType.U16, typeof(byte))]
    public void WhenIntegralTargetCannotHoldTheRange_ThenConfigurationExceptionIsThrown(ModbusDataType dataType, Type propertyType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(new ModbusRegisterAttribute(0, dataType), propertyType, "Test.Property", hasDynamicScale: false));
    }

    [Fact]
    public void WhenNotAvailableValueTargetsNonNullable_ThenConfigurationExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(
                new ModbusRegisterAttribute(0, ModbusDataType.U16) { NotAvailableValue = ModbusNotAvailableValue.SignedMaximum },
                typeof(int), "Test.Property", hasDynamicScale: false));
    }

    [Theory]
    [InlineData(ModbusDataType.String, typeof(int))]
    [InlineData(ModbusDataType.Boolean, typeof(int))]
    [InlineData(ModbusDataType.U16, typeof(string))]
    [InlineData(ModbusDataType.F32, typeof(int))]
    public void WhenClrTypeDoesNotFitDataType_ThenConfigurationExceptionIsThrown(ModbusDataType dataType, Type propertyType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(new ModbusRegisterAttribute(0, dataType) { Length = dataType == ModbusDataType.String ? 1 : 0 },
                propertyType, "Test.Property", hasDynamicScale: false));
    }

    [Fact]
    public void WhenConvertingMaximumU64IntoDecimal_ThenValueIsExact()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64), typeof(decimal?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);

        // Assert
        Assert.Equal(18446744073709551615m, value);
    }

    [Fact]
    public void WhenConvertingU64IntoUnsignedLong_ThenValueIsKept()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64), typeof(ulong?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);

        // Assert
        Assert.Equal(ulong.MaxValue, value);
    }

    [Fact]
    public void WhenConvertingS64IntoLong_ThenSignIsKept()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S64), typeof(long?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE]);

        // Assert
        Assert.Equal(-2L, value);
    }

    [Fact]
    public void WhenScalingU64WithDynamicScaleFactor_ThenPowerOfTenIsApplied()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64) { ScaleFactorProperty = "Factor" },
            typeof(decimal?), [0, 0, 0, 0, 0, 0, 0, 150], exponent: 3);

        // Assert
        Assert.Equal(150000m, value);
    }

    [Fact]
    public void WhenU64IsUnsignedMaximumPattern_ThenValueIsNull()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64) { NotAvailableValue = ModbusNotAvailableValue.UnsignedMaximum },
            typeof(decimal?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenConvertingU64IntoLong_ThenConfigurationExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() => Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64), typeof(long?), new byte[8]));
    }

    [Fact]
    public void WhenConvertingS64IntoUnsignedLong_ThenConfigurationExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() => Convert(new ModbusRegisterAttribute(0, ModbusDataType.S64), typeof(ulong?), new byte[8]));
    }

    [Fact]
    public void WhenConvertingNegativeS64IntoDecimal_ThenSignIsKept()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S64), typeof(decimal?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE]);

        // Assert
        Assert.Equal(-2m, value);
    }

    [Fact]
    public void WhenConvertingNegativeS16IntoShortBackedEnum_ThenNegativeMemberIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S16), typeof(Direction?), [0xFF, 0xFE]);

        // Assert
        Assert.Equal(Direction.Reverse, value);
    }

    [Fact]
    public void WhenConvertingNegativeS64IntoLongBackedEnum_ThenNegativeMemberIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S64), typeof(Offset?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFE]);

        // Assert
        Assert.Equal(Offset.Negative, value);
    }

    [Fact]
    public void WhenConvertingU64AboveLongMaximumIntoUnsignedLongBackedEnum_ThenValueIsNotTruncated()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64), typeof(Marker?), [0x80, 0, 0, 0, 0, 0, 0, 0x01]);

        // Assert
        Assert.Equal(Marker.High, value);
    }

    [Fact]
    public void WhenScaleIsCombinedWithDynamicScaleFactorIntoDecimal_ThenBothApplyExactly()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { Scale = 0.01, ScaleFactorProperty = "Factor" },
            typeof(decimal?), [0x11, 0xC6], exponent: -2);

        // Assert
        Assert.Equal(0.455m, value);
    }

    [Fact]
    public void WhenScaleIsCombinedWithDynamicScaleFactorIntoDouble_ThenBothApply()
    {
        // Act
        var value = (double?)Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { Scale = 0.01, ScaleFactorProperty = "Factor" },
            typeof(double?), [0x11, 0xC6], exponent: -2);

        // Assert
        Assert.NotNull(value);
        Assert.Equal(0.455, value.Value, 10);
    }

    [Fact]
    public void WhenU16TargetsTimeSpan_ThenValueIsSeconds()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16), typeof(TimeSpan), [0x00, 0x5A]);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(90), value);
    }

    [Fact]
    public void WhenU32MillisecondsTargetsTimeSpanWithScale_ThenValueIsExact()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U32) { Scale = 0.001 }, typeof(TimeSpan?), [0x00, 0x00, 0x05, 0xDC]);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(1500), value);
    }

    [Fact]
    public void WhenS16TargetsTimeSpanWithDynamicScaleFactor_ThenPowerOfTenIsApplied()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.S16) { ScaleFactorProperty = "Factor" },
            typeof(TimeSpan?), [0xFF, 0xF1], exponent: -1);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(-1.5), value);
    }

    [Fact]
    public void WhenTimeSpanIsFinerThanATick_ThenItIsTruncated()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { Scale = 1e-9 }, typeof(TimeSpan), [0x00, 0x96]);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(1), value);
    }

    [Fact]
    public void WhenRawMatchesNotAvailableValueForTimeSpan_ThenNullIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16) { NotAvailableValue = ModbusNotAvailableValue.UnsignedMaximum },
            typeof(TimeSpan?), [0xFF, 0xFF]);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenIntegerIsOutsideTimeSpanRange_ThenOverflowExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<OverflowException>(() =>
            Convert(new ModbusRegisterAttribute(0, ModbusDataType.U64), typeof(TimeSpan?), [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]));
    }

    [Fact]
    public void WhenF32TargetsTimeSpan_ThenValueIsSeconds()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(TimeSpan), [0x3F, 0xC0, 0x00, 0x00]);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(1.5), value);
    }

    [Theory]
    [InlineData(new byte[] { 0x7F, 0xC0, 0x00, 0x00 })] // NaN
    [InlineData(new byte[] { 0x7F, 0x80, 0x00, 0x00 })] // +Infinity
    [InlineData(new byte[] { 0x60, 0xAD, 0x78, 0xEC })] // 1e20, beyond the TimeSpan range
    public void WhenFloatCannotBeTimeSpanForNullableTimeSpan_ThenNullIsReturned(byte[] raw)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(TimeSpan?), raw);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenNaNFloatTargetsNonNullableTimeSpan_ThenOverflowExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<OverflowException>(() =>
            Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32), typeof(TimeSpan), [0x7F, 0xC0, 0x00, 0x00]));
    }

    [Theory]
    [InlineData(ModbusDataType.Boolean)]
    [InlineData(ModbusDataType.String)]
    public void WhenDataTypeCannotBeTimeSpan_ThenConfigurationExceptionIsThrown(ModbusDataType dataType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(new ModbusRegisterAttribute(0, dataType) { Length = dataType == ModbusDataType.String ? 1 : 0 },
                typeof(TimeSpan?), "Test.Property", hasDynamicScale: false));
    }

    [Theory]
    [InlineData(9, null)]
    [InlineData(10, 10)]
    [InlineData(15, 15)]
    [InlineData(20, 20)]
    [InlineData(21, null)]
    public void WhenIntegerIsOutsideRange_ThenNullIsReturned(ushort raw, int? expected)
    {
        // Arrange
        var attribute = new ModbusRegisterAttribute(0, ModbusDataType.U16) { Minimum = 10, Maximum = 20 };

        // Act
        var value = Convert(attribute, typeof(int?), [(byte)(raw >> 8), (byte)raw]);

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, 0.0)]
    [InlineData(100, 10.0)]
    [InlineData(101, null)]
    public void WhenScaledValueIsOutsideRange_ThenNullIsReturned(short raw, double? expected)
    {
        // Arrange
        var attribute = new ModbusRegisterAttribute(0, ModbusDataType.S16) { Scale = 0.1, Minimum = 0, Maximum = 10 };

        // Act
        var value = Convert(attribute, typeof(decimal?), [(byte)(raw >> 8), (byte)raw]);

        // Assert
        Assert.Equal(expected is { } number ? (decimal)number : null, value);
    }

    [Theory]
    [InlineData(10000, 100.0)]
    [InlineData(10001, null)]
    public void WhenDynamicallyScaledValueIsOutsideRange_ThenNullIsReturned(ushort raw, double? expected)
    {
        // Arrange
        var attribute = new ModbusRegisterAttribute(0, ModbusDataType.U16) { ScaleFactorProperty = "Factor", Maximum = 100 };

        // Act
        var value = Convert(attribute, typeof(double?), [(byte)(raw >> 8), (byte)raw], exponent: -2);

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(new byte[] { 0x42, 0xC8, 0x00, 0x00 }, 1.0)] // 100
    [InlineData(new byte[] { 0x42, 0xC9, 0x00, 0x00 }, null)] // 100.5
    [InlineData(new byte[] { 0xBF, 0x80, 0x00, 0x00 }, null)] // -1
    [InlineData(new byte[] { 0x00, 0x00, 0x00, 0x00 }, 0.0)] // 0
    public void WhenScaledFloatIsOutsideRange_ThenNullIsReturned(byte[] raw, double? expected)
    {
        // Arrange
        var attribute = new ModbusRegisterAttribute(0, ModbusDataType.F32) { Scale = 0.01, Minimum = 0, Maximum = 1 };

        // Act
        var value = Convert(attribute, typeof(decimal?), raw);

        // Assert
        Assert.Equal(expected is { } number ? (decimal)number : null, value);
    }

    [Theory]
    [InlineData(typeof(float?))]
    [InlineData(typeof(double?))]
    [InlineData(typeof(decimal?))]
    public void WhenFloatIsNaNAndRangeIsSet_ThenNullIsReturned(Type propertyType)
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32) { Minimum = 0 }, propertyType, [0x7F, 0xC0, 0x00, 0x00]);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public void WhenFloatEqualsMaximumInFloatPrecision_ThenValueIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.F32) { Maximum = 0.1 }, typeof(float?), [0x3D, 0xCC, 0xCC, 0xCD]);

        // Assert
        Assert.Equal(0.1f, value);
    }

    [Fact]
    public void WhenRawMatchesNotAvailableValueAndIsInRange_ThenNullIsReturned()
    {
        // Act
        var value = Convert(new ModbusRegisterAttribute(0, ModbusDataType.U16)
            {
                NotAvailableValue = ModbusNotAvailableValue.UnsignedMaximum,
                Maximum = ushort.MaxValue
            },
            typeof(int?), [0xFF, 0xFF]);

        // Assert
        Assert.Null(value);
    }

    [Theory]
    [InlineData(ModbusDataType.U16, typeof(int))]
    [InlineData(ModbusDataType.F32, typeof(double))]
    [InlineData(ModbusDataType.Boolean, typeof(bool?))]
    [InlineData(ModbusDataType.String, typeof(string))]
    [InlineData(ModbusDataType.U16, typeof(bool?))]
    [InlineData(ModbusDataType.U16, typeof(Mode?))]
    [InlineData(ModbusDataType.U16, typeof(TimeSpan?))]
    public void WhenRangeIsUsedWithUnsupportedType_ThenConfigurationExceptionIsThrown(ModbusDataType dataType, Type propertyType)
    {
        // Act & Assert
        Assert.Throws<ModbusConfigurationException>(() =>
            ModbusValueConverters.Create(
                new ModbusRegisterAttribute(0, dataType) { Length = dataType == ModbusDataType.String ? 1 : 0, Minimum = 0 },
                propertyType, "Test.Property", hasDynamicScale: false));
    }
}
