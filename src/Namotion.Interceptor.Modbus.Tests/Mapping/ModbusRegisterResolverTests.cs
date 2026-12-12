using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Modbus.Tests.Mapping;

public partial class ModbusRegisterResolverTests
{
    [InterceptorSubject]
    public partial class ResolverRoot
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.S16, ScaleFactorProperty = nameof(PowerScaleFactor))]
        public partial decimal? Power { get; set; }

        [ModbusRegister(2, ModbusDataType.S16)]
        public partial short? PowerScaleFactor { get; set; }

        public partial ResolverChild? Child { get; set; }

        public partial ResolverUnit? Unit { get; set; }
    }

    [InterceptorSubject]
    public partial class ResolverChild : IModbusBaseAddressProvider
    {
        public int BaseAddress { get; init; }

        [ModbusRegister(5, ModbusDataType.U16, AddressSpace = ModbusAddressSpace.InputRegister)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class ResolverUnit : IModbusUnitIdProvider
    {
        public byte UnitId => 7;

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        public partial ResolverChild? Nested { get; set; }
    }

    [InterceptorSubject]
    public partial class ScaleAndScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, Scale = 0.1, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.S16)]
        public partial short? Factor { get; set; }
    }

    [InterceptorSubject]
    public partial class MissingScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = "Missing")]
        public partial decimal? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class StringWithoutLengthSubject
    {
        [ModbusRegister(0, ModbusDataType.String)]
        public partial string? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class LongStringSubject
    {
        [ModbusRegister(65386, ModbusDataType.String, Length = 150)]
        public partial string? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class LongStringOverflowSubject
    {
        [ModbusRegister(65387, ModbusDataType.String, Length = 150)]
        public partial string? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class StringLongerThanAddressSpaceSubject
    {
        [ModbusRegister(0, ModbusDataType.String, Length = 65537)]
        public partial string? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class LengthOnIntegerSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, Length = 2)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class BooleanInRegisterSubject
    {
        [ModbusRegister(0, ModbusDataType.Boolean)]
        public partial bool? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class IntegerInCoilSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, AddressSpace = ModbusAddressSpace.Coil)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class AddressOverflowSubject
    {
        [ModbusRegister(65535, ModbusDataType.U32)]
        public partial long? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class NegativeAddressSubject
    {
        [ModbusRegister(-1, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
    public sealed class PresetRegisterAttribute : ModbusRegisterAttribute
    {
        public PresetRegisterAttribute(int address)
            : base(address, ModbusDataType.S16)
        {
            AddressSpace = ModbusAddressSpace.InputRegister;
            NotAvailableValue = ModbusNotAvailableValue.SignedMaximum;
        }
    }

    [InterceptorSubject]
    public partial class PresetSubject
    {
        [PresetRegister(4)]
        public partial decimal? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class DuplicateRegisterSubject
    {
        [ModbusRegister(0, ModbusDataType.S16)]
        [PresetRegister(1)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class HugeAddressSubject
    {
        [ModbusRegister(int.MaxValue, ModbusDataType.U32)]
        public partial long? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class HugeBaseAddressSubject : IModbusBaseAddressProvider
    {
        public int BaseAddress => int.MaxValue - 1;

        [ModbusRegister(1, ModbusDataType.U32)]
        public partial long? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UndefinedDataTypeSubject
    {
        [ModbusRegister(0, (ModbusDataType)99)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UndefinedSpaceSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, AddressSpace = (ModbusAddressSpace)99)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UndefinedWordOrderSubject
    {
        [ModbusRegister(0, ModbusDataType.U32, WordOrder = (ModbusWordOrder)99)]
        public partial long? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UndefinedNotAvailableValueSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, NotAvailableValue = (ModbusNotAvailableValue)99)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class MinimumAboveMaximumSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, Minimum = 10, Maximum = 5)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class InfiniteMaximumSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, Maximum = double.PositiveInfinity)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class RangeOnScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = nameof(Value))]
        public partial decimal? Power { get; set; }

        [ModbusRegister(1, ModbusDataType.S16, Minimum = -3, Maximum = 3)]
        public partial short? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class ChainedScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Power { get; set; }

        [ModbusRegister(1, ModbusDataType.S16, ScaleFactorProperty = nameof(FactorOfFactor))]
        public partial decimal? Factor { get; set; }

        [ModbusRegister(2, ModbusDataType.S16)]
        public partial short? FactorOfFactor { get; set; }
    }

    [InterceptorSubject]
    public partial class FloatScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.S16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.F32)]
        public partial float? Factor { get; set; }
    }

    [InterceptorSubject]
    public partial class U16ScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.S16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Factor { get; set; }
    }

    [InterceptorSubject]
    public partial class U32ScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.S16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.U32)]
        public partial long? Factor { get; set; }
    }

    [InterceptorSubject]
    public partial class ContainerSubject
    {
        public partial List<ResolverChild> Items { get; set; }

        public partial Dictionary<string, ResolverChild> ItemsByName { get; set; }

        public ContainerSubject()
        {
            Items = [];
            ItemsByName = [];
        }
    }

    [InterceptorSubject]
    public partial class SharedChildSubject
    {
        public partial ResolverChild? First { get; set; }

        public partial ResolverChild? Second { get; set; }
    }

    [InterceptorSubject]
    public partial class CycleSubject
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        public partial CycleSubject? Next { get; set; }
    }

    [InterceptorSubject]
    public partial class ProviderParent
    {
        [ModbusRegister(0, ModbusDataType.S16)]
        public partial short? CurrentScaleFactor { get; set; }

        public partial ProviderChild? Child { get; set; }
    }

    [InterceptorSubject]
    public partial class ProviderChild : IModbusBaseAddressProvider, IModbusScaleFactorProvider
    {
        public ProviderChild(ProviderParent parent)
        {
            Parent = parent;
        }

        public ProviderParent Parent { get; }

        public int BaseAddress => 10;

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial decimal? Current { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Status { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Current) ? new PropertyReference(Parent, nameof(ProviderParent.CurrentScaleFactor)) : null;
    }

    [InterceptorSubject]
    public partial class ConflictingProviderSubject : IModbusScaleFactorProvider
    {
        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.S16)]
        public partial short? Factor { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Value) ? new PropertyReference(this, nameof(Factor)) : null;
    }

    [InterceptorSubject]
    public partial class MissingProvidedScaleFactorSubject : IModbusScaleFactorProvider
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial decimal? Value { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Value) ? new PropertyReference(this, "Missing") : null;
    }

    [InterceptorSubject]
    public partial class DecliningProviderSubject : IModbusScaleFactorProvider
    {
        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Value { get; set; }

        [ModbusRegister(1, ModbusDataType.S16)]
        public partial short? Factor { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName) => null;
    }

    [InterceptorSubject]
    public partial class DurationProviderSubject : IModbusScaleFactorProvider
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial TimeSpan? Duration { get; set; }

        [ModbusRegister(1, ModbusDataType.S16)]
        public partial short? DurationScaleFactor { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Duration) ? new PropertyReference(this, nameof(DurationScaleFactor)) : null;
    }

    [InterceptorSubject]
    public partial class GuardedParent : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(ModelId), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? ModelId { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        public partial GuardedChild? Child { get; set; }
    }

    [InterceptorSubject]
    public partial class GuardedChild
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UnmappedGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal("Missing", 1);

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class FloatEqualGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Marker), 1);

        [ModbusRegister(0, ModbusDataType.F32)]
        public partial float? Marker { get; set; }

        [ModbusRegister(2, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class FloatNotZeroGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.NotZero(nameof(Marker));

        [ModbusRegister(0, ModbusDataType.F32)]
        public partial float? Marker { get; set; }

        [ModbusRegister(2, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UnmappedSubjectWithGuard : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal("Missing", 1);

        public partial string? Name { get; set; }
    }

    [InterceptorSubject]
    public partial class NarrowGuardSubject : IModbusGuardProvider
    {
        public static long ExpectedValue { get; set; }

        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Marker), ExpectedValue);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Marker { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class NamelessGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => default(ModbusGuard);

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class UnguardedScaleFactorParent
    {
        [ModbusRegister(100, ModbusDataType.S16)]
        public partial short? CurrentScaleFactor { get; set; }

        public partial GuardedScaledChild? Child { get; set; }
    }

    [InterceptorSubject]
    public partial class GuardedScaledChild : IModbusGuardProvider, IModbusScaleFactorProvider
    {
        public GuardedScaledChild(UnguardedScaleFactorParent parent)
        {
            Parent = parent;
        }

        public UnguardedScaleFactorParent Parent { get; }

        public ModbusGuard? Guard => ModbusGuard.NotZero(nameof(Rated));

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial decimal? Current { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Rated { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Current) ? new PropertyReference(Parent, nameof(UnguardedScaleFactorParent.CurrentScaleFactor)) : null;
    }

    [InterceptorSubject]
    public partial class GuardedScaleFactorParent : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(ModelId), 1);

        [ModbusRegister(100, ModbusDataType.U16)]
        public partial int? ModelId { get; set; }

        [ModbusRegister(101, ModbusDataType.S16)]
        public partial short? CurrentScaleFactor { get; set; }

        public partial InheritingScaledChild? Child { get; set; }
    }

    [InterceptorSubject]
    public partial class InheritingScaledChild : IModbusScaleFactorProvider
    {
        public InheritingScaledChild(GuardedScaleFactorParent parent)
        {
            Parent = parent;
        }

        public GuardedScaleFactorParent Parent { get; }

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial decimal? Current { get; set; }

        public PropertyReference? TryGetScaleFactorProperty(string propertyName)
            => propertyName == nameof(Current) ? new PropertyReference(Parent, nameof(GuardedScaleFactorParent.CurrentScaleFactor)) : null;
    }

    [Fact]
    public void WhenScaleFactorIsUnderAnotherGuard_ThenResolveThrows()
    {
        // Arrange
        var parent = new UnguardedScaleFactorParent(CreateContext());
        parent.Child = new GuardedScaledChild(parent);

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(parent, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.Equal(
            "Invalid Modbus mapping on Child.Current: The scale factor CurrentScaleFactor must be under the same guard as the value it scales.",
            exception.Message);
    }

    [Fact]
    public void WhenScaleFactorIsUnderTheSameInheritedGuard_ThenItResolves()
    {
        // Arrange
        var parent = new GuardedScaleFactorParent(CreateContext());
        var child = new InheritingScaledChild(parent);
        parent.Child = child;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(parent, 1, new HashSet<PropertyReference>());

        // Assert
        var current = Find(bindings, child, nameof(InheritingScaledChild.Current));
        var scaleFactor = Find(bindings, parent, nameof(GuardedScaleFactorParent.CurrentScaleFactor));
        Assert.Same(scaleFactor, current.ScaleFactor);
        Assert.Same(Find(bindings, parent, nameof(GuardedScaleFactorParent.ModelId)), current.Guard);
        Assert.Same(current.Guard, scaleFactor.Guard);
    }

    [Theory]
    [InlineData(70000L)]
    [InlineData(-1L)]
    public void WhenEqualGuardValueDoesNotFitTheRegister_ThenResolveThrows(long expectedValue)
    {
        // Arrange
        NarrowGuardSubject.ExpectedValue = expectedValue;
        var subject = new NarrowGuardSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on ", exception.Message);
        Assert.Contains(nameof(NarrowGuardSubject.Marker), exception.Message);
    }

    [Fact]
    public void WhenGuardHasNoPropertyName_ThenResolveThrows()
    {
        // Arrange
        var subject = new NamelessGuardSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on ", exception.Message);
    }

    private static IInterceptorSubjectContext CreateContext()
        => InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();

    private static ModbusRegisterBinding Find(IEnumerable<ModbusRegisterBinding> bindings, IInterceptorSubject subject, string propertyName)
        => bindings.Single(binding => ReferenceEquals(binding.Property.Subject, subject) && binding.Property.Name == propertyName);

    [Fact]
    public void WhenSubjectTreeHasRegisters_ThenBindingsHaveAbsoluteAddressesAndUnitIds()
    {
        // Arrange
        var root = new ResolverRoot(CreateContext());
        var child = new ResolverChild { BaseAddress = 100 };
        var nested = new ResolverChild { BaseAddress = 200 };
        var unit = new ResolverUnit { Nested = nested };
        root.Child = child;
        root.Unit = unit;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, defaultUnitId: 1, excludedProperties: new HashSet<PropertyReference>());

        // Assert
        Assert.Equal(6, bindings.Count);
        var rootBinding = Find(bindings, root, nameof(ResolverRoot.Value));
        Assert.Equal((byte)1, rootBinding.UnitId);
        Assert.Equal(0, rootBinding.Address);
        var childBinding = Find(bindings, child, nameof(ResolverChild.Value));
        Assert.Equal((byte)1, childBinding.UnitId);
        Assert.Equal(105, childBinding.Address);
        Assert.Equal(ModbusAddressSpace.InputRegister, childBinding.AddressSpace);
        Assert.Equal((byte)7, Find(bindings, unit, nameof(ResolverUnit.Value)).UnitId);
        var nestedBinding = Find(bindings, nested, nameof(ResolverChild.Value));
        Assert.Equal((byte)7, nestedBinding.UnitId);
        Assert.Equal(205, nestedBinding.Address);
    }

    [Fact]
    public void WhenScaleFactorPropertyIsSet_ThenBindingIsLinked()
    {
        // Arrange
        var root = new ResolverRoot(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, 1, new HashSet<PropertyReference>());

        // Assert
        var power = Find(bindings, root, nameof(ResolverRoot.Power));
        Assert.Same(Find(bindings, root, nameof(ResolverRoot.PowerScaleFactor)), power.ScaleFactor);
    }

    [Fact]
    public void WhenScaleIsCombinedWithScaleFactorProperty_ThenBindingIsLinked()
    {
        // Arrange
        var subject = new ScaleAndScaleFactorSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var value = Find(bindings, subject, nameof(ScaleAndScaleFactorSubject.Value));
        Assert.Same(Find(bindings, subject, nameof(ScaleAndScaleFactorSubject.Factor)), value.ScaleFactor);
    }

    [Fact]
    public void WhenProviderSuppliesScaleFactorOfAnotherSubject_ThenBindingIsLinked()
    {
        // Arrange
        var parent = new ProviderParent(CreateContext());
        var child = new ProviderChild(parent);
        parent.Child = child;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(parent, 1, new HashSet<PropertyReference>());

        // Assert
        Assert.Same(Find(bindings, parent, nameof(ProviderParent.CurrentScaleFactor)), Find(bindings, child, nameof(ProviderChild.Current)).ScaleFactor);
        Assert.Null(Find(bindings, child, nameof(ProviderChild.Status)).ScaleFactor);
    }

    [Fact]
    public void WhenProviderReturnsNullForPropertyWithScaleFactorProperty_ThenAttributeScaleFactorIsLinked()
    {
        // Arrange
        var subject = new DecliningProviderSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var value = Find(bindings, subject, nameof(DecliningProviderSubject.Value));
        Assert.Same(Find(bindings, subject, nameof(DecliningProviderSubject.Factor)), value.ScaleFactor);
    }

    [Fact]
    public void WhenProviderSuppliesScaleFactorForTimeSpanProperty_ThenReaderAppliesIt()
    {
        // Arrange
        var subject = new DurationProviderSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var duration = Find(bindings, subject, nameof(DurationProviderSubject.Duration));
        Assert.Same(Find(bindings, subject, nameof(DurationProviderSubject.DurationScaleFactor)), duration.ScaleFactor);
        Assert.Equal(TimeSpan.FromSeconds(1.5), duration.Reader(new byte[] { 0x00, 0x0F }, -1));
    }

    [Fact]
    public void WhenProvidedScaleFactorIsNotMapped_ThenConfigurationExceptionNamesItsSubject()
    {
        // Arrange
        var subject = new MissingProvidedScaleFactorSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(
            () => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.Contains($"'Missing' of {nameof(MissingProvidedScaleFactorSubject)}", exception.Message);
    }

    [Fact]
    public void WhenStringIsLongerThanOneRequestAndEndsAtTheLastAddress_ThenBindingIsCreated()
    {
        // Arrange
        var subject = new LongStringSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var binding = Assert.Single(bindings);
        Assert.Equal((65386, 150), (binding.Address, binding.Count));
        Assert.Equal(300, binding.CurrentRaw.Length);
    }

    [Fact]
    public void WhenPropertyIsExcluded_ThenNoBindingIsCreated()
    {
        // Arrange
        var root = new ResolverRoot(CreateContext());
        var excluded = new HashSet<PropertyReference> { new(root, nameof(ResolverRoot.Value)) };

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, 1, excluded);

        // Assert
        Assert.DoesNotContain(bindings, binding => binding.Property.Name == nameof(ResolverRoot.Value));
    }

    [Fact]
    public void WhenAttributeIsDerivedWithPresets_ThenPresetsApply()
    {
        // Arrange
        var subject = new PresetSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var binding = Assert.Single(bindings);
        Assert.Equal(4, binding.Address);
        Assert.Equal(ModbusAddressSpace.InputRegister, binding.AddressSpace);
        Assert.Null(binding.Reader(new byte[] { 0x7F, 0xFF }, 0));
    }

    [Fact]
    public void WhenPropertyHasMultipleRegisterAttributes_ThenConfigurationExceptionNamesProperty()
    {
        // Arrange
        var subject = new DuplicateRegisterSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(
            () => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on Value:", exception.Message);
    }

    [Fact]
    public void WhenSubjectsAreCollectionAndDictionaryItems_ThenEachItemIsResolvedWithItsOwnPath()
    {
        // Arrange
        var root = new ContainerSubject(CreateContext());
        var first = new ResolverChild { BaseAddress = 100 };
        var second = new ResolverChild { BaseAddress = 200 };
        var named = new ResolverChild { BaseAddress = 300 };
        root.Items = [first, second];
        root.ItemsByName = new Dictionary<string, ResolverChild> { ["pump"] = named };

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, 1, new HashSet<PropertyReference>());

        // Assert
        Assert.Equal(3, bindings.Count);
        Assert.Equal("Items[0].Value", Find(bindings, first, nameof(ResolverChild.Value)).Path);
        Assert.Equal("Items[1].Value", Find(bindings, second, nameof(ResolverChild.Value)).Path);
        Assert.Equal("ItemsByName[pump].Value", Find(bindings, named, nameof(ResolverChild.Value)).Path);
        Assert.Equal(305, Find(bindings, named, nameof(ResolverChild.Value)).Address);
    }

    [Fact]
    public void WhenChildSubjectIsReferencedTwice_ThenItIsResolvedOnce()
    {
        // Arrange
        var root = new SharedChildSubject(CreateContext());
        var shared = new ResolverChild { BaseAddress = 100 };
        root.First = shared;
        root.Second = shared;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, 1, new HashSet<PropertyReference>());

        // Assert
        Assert.Equal(105, Assert.Single(bindings).Address);
    }

    [Fact]
    public void WhenSubjectGraphHasCycle_ThenEachSubjectIsResolvedOnce()
    {
        // Arrange
        var root = new CycleSubject(CreateContext());
        var next = new CycleSubject();
        root.Next = next;
        next.Next = root;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(root, 1, new HashSet<PropertyReference>());

        // Assert
        Assert.Equal(2, bindings.Count);
        Assert.Equal("Value", Find(bindings, root, nameof(CycleSubject.Value)).Path);
        Assert.Equal("Next.Value", Find(bindings, next, nameof(CycleSubject.Value)).Path);
    }

    [Fact]
    public void WhenScaleFactorPropertyIsExcluded_ThenConfigurationExceptionIsThrown()
    {
        // Arrange
        var root = new ResolverRoot(CreateContext());
        var excluded = new HashSet<PropertyReference> { new(root, nameof(ResolverRoot.PowerScaleFactor)) };

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(root, 1, excluded));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on Power:", exception.Message);
    }

    [Fact]
    public void WhenSubjectProvidesAGuard_ThenItsBindingsReferenceTheGuardBinding()
    {
        // Arrange
        var parent = new GuardedParent(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(parent, 1, new HashSet<PropertyReference>());

        // Assert
        var guard = Find(bindings, parent, nameof(GuardedParent.ModelId));
        Assert.Same(guard, guard.Guard);
        Assert.True(guard.IsGuardedBySelf);
        var value = Find(bindings, parent, nameof(GuardedParent.Value));
        Assert.Same(guard, value.Guard);
        Assert.False(value.IsGuardedBySelf);
        Assert.Equal(103, guard.GuardExpectedValue);
        Assert.Equal(103, value.GuardExpectedValue);
    }

    [Fact]
    public void WhenChildHasNoGuard_ThenItInheritsTheNearestAncestorsGuard()
    {
        // Arrange
        var parent = new GuardedParent(CreateContext());
        var child = new GuardedChild();
        parent.Child = child;

        // Act
        var bindings = ModbusRegisterResolver.Resolve(parent, 1, new HashSet<PropertyReference>());

        // Assert
        var childValue = Find(bindings, child, nameof(GuardedChild.Value));
        Assert.Same(Find(bindings, parent, nameof(GuardedParent.ModelId)), childValue.Guard);
        Assert.Equal(103, childValue.GuardExpectedValue);
    }

    [Fact]
    public void WhenGuardPropertyIsNotMapped_ThenResolveThrows()
    {
        // Arrange
        var subject = new UnmappedGuardSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on ", exception.Message);
        Assert.Contains("Missing", exception.Message);
    }

    [Fact]
    public void WhenGuardPropertyIsExcluded_ThenResolveThrows()
    {
        // Arrange
        var parent = new GuardedParent(CreateContext());
        var excluded = new HashSet<PropertyReference> { new(parent, nameof(GuardedParent.ModelId)) };

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(parent, 1, excluded));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on ", exception.Message);
        Assert.Contains(nameof(GuardedParent.ModelId), exception.Message);
    }

    [Fact]
    public void WhenEqualGuardIsNotAnInteger_ThenResolveThrows()
    {
        // Arrange
        var subject = new FloatEqualGuardSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(() => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on ", exception.Message);
        Assert.Contains("Marker", exception.Message);
    }

    [Fact]
    public void WhenNotZeroGuardIsAFloat_ThenItResolves()
    {
        // Arrange
        var subject = new FloatNotZeroGuardSubject(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        var value = Find(bindings, subject, nameof(FloatNotZeroGuardSubject.Value));
        Assert.Same(Find(bindings, subject, nameof(FloatNotZeroGuardSubject.Marker)), value.Guard);
        Assert.Null(value.GuardExpectedValue);
    }

    [Fact]
    public void WhenGuardedSubjectHasNoBindings_ThenResolveSucceeds()
    {
        // Arrange
        var subject = new UnmappedSubjectWithGuard(CreateContext());

        // Act
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());

        // Assert
        Assert.Empty(bindings);
    }

    [Fact]
    public void WhenScaleFactorHasAScaleFactor_ThenResolveThrows()
    {
        // Arrange
        var subject = new ChainedScaleFactorSubject(CreateContext());

        // Act & Assert
        var exception = Assert.Throws<ModbusConfigurationException>(
            () => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));
        Assert.Equal("Invalid Modbus mapping on Factor: A scale factor property cannot have a scale factor of its own.", exception.Message);
    }

    public static TheoryData<Func<IInterceptorSubjectContext, IInterceptorSubject>> InvalidSubjects => new()
    {
        context => new MissingScaleFactorSubject(context),
        context => new FloatScaleFactorSubject(context),
        context => new U16ScaleFactorSubject(context),
        context => new U32ScaleFactorSubject(context),
        context => new StringWithoutLengthSubject(context),
        context => new LengthOnIntegerSubject(context),
        context => new LongStringOverflowSubject(context),
        context => new StringLongerThanAddressSpaceSubject(context),
        context => new BooleanInRegisterSubject(context),
        context => new IntegerInCoilSubject(context),
        context => new AddressOverflowSubject(context),
        context => new NegativeAddressSubject(context),
        context => new HugeAddressSubject(context),
        context => new HugeBaseAddressSubject(context),
        context => new UndefinedDataTypeSubject(context),
        context => new UndefinedSpaceSubject(context),
        context => new UndefinedWordOrderSubject(context),
        context => new UndefinedNotAvailableValueSubject(context),
        context => new ConflictingProviderSubject(context),
        context => new MissingProvidedScaleFactorSubject(context),
        context => new MinimumAboveMaximumSubject(context),
        context => new InfiniteMaximumSubject(context),
        context => new RangeOnScaleFactorSubject(context),
    };

    [Theory]
    [MemberData(nameof(InvalidSubjects))]
    public void WhenMappingIsInvalid_ThenConfigurationExceptionNamesProperty(Func<IInterceptorSubjectContext, IInterceptorSubject> createSubject)
    {
        // Arrange
        var subject = createSubject(CreateContext());

        // Act
        var exception = Assert.Throws<ModbusConfigurationException>(
            () => ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>()));

        // Assert
        Assert.StartsWith("Invalid Modbus mapping on Value:", exception.Message);
    }
}
