using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Services.Tests.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests;

public class RegisteredSubjectMethodExtensionsTests
{
    [Fact]
    public void WhenUnrelatedGettersThrow_ThenMethodDiscoveryStillFindsAllSupportedMetadataShapes()
    {
        // Arrange
        var subject = new MethodDiscoveryGetterSubject(CreateContext());
        var registered = subject.TryGetRegisteredSubject()!;

        // Act
        var all = registered.GetAllMethods(browsableOnly: true);

        // Assert
        Assert.Equal(new[] { "Object", "Interface", "Subclass" }, all.Select(method => method.Title));
    }

    [Fact]
    public void WhenASubjectHasNoDeleteOperation_ThenGetDeleteOperationReturnsNull()
    {
        // Arrange
        var registered = new NoMethodsSubject(CreateContext()).TryGetRegisteredSubject()!;
        AddOperation(registered, "Remove", OperationPurpose.None, position: 0);

        // Act
        var deleteOperation = registered.GetDeleteOperation(browsableOnly: true);

        // Assert
        Assert.Null(deleteOperation);
    }

    [Fact]
    public void WhenASubjectHasSeveralDeleteOperations_ThenTheOneWithTheLowestPositionIsReturned()
    {
        // Arrange
        var registered = new NoMethodsSubject(CreateContext()).TryGetRegisteredSubject()!;
        AddOperation(registered, "Later", OperationPurpose.Delete, position: 5);
        AddOperation(registered, "First", OperationPurpose.Delete, position: 1);

        // Act
        var deleteOperation = registered.GetDeleteOperation(browsableOnly: true);

        // Assert
        Assert.Equal("First", deleteOperation?.Title);
    }

    [Fact]
    public void WhenTheDeleteOperationIsNotBrowsable_ThenOnlyGetDeleteOperationForAllMethodsReturnsIt()
    {
        // Arrange
        var registered = new NoMethodsSubject(CreateContext()).TryGetRegisteredSubject()!;
        AddOperation(registered, "Remove", OperationPurpose.Delete, position: 0, isBrowsable: false);

        // Act
        var browsable = registered.GetDeleteOperation(browsableOnly: true);
        var any = registered.GetDeleteOperation(browsableOnly: false);

        // Assert
        Assert.Null(browsable);
        Assert.Equal("Remove", any?.Title);
    }

    [Fact]
    public void WhenASubjectHasEditAndDeleteOperations_ThenGetEditOperationReturnsTheEditOperation()
    {
        // Arrange
        var registered = new NoMethodsSubject(CreateContext()).TryGetRegisteredSubject()!;
        AddOperation(registered, "Remove", OperationPurpose.Delete, position: 0);
        AddOperation(registered, "Save", OperationPurpose.Edit, position: 1);

        // Act
        var editOperation = registered.GetEditOperation(browsableOnly: true);

        // Assert
        Assert.Equal("Save", editOperation?.Title);
    }

    [Fact]
    public void WhenTheViewerMayInvokeTheEnabledEditOperation_ThenTheyMaySaveThroughIt()
    {
        // Arrange
        var subject = new EditOperationTestSubject(CreateContext());

        // Act
        var canInvoke = FixedPermissions.Unrestricted.CanInvokeEditOperation(subject);
        var canInvokeWithoutPermissions = FixedPermissions.DenyAll.CanInvokeEditOperation(subject);

        // Assert
        Assert.True(canInvoke);
        Assert.False(canInvokeWithoutPermissions);
    }

    [Fact]
    public void WhenTheEditOperationIsDisabled_ThenNoViewerMaySaveThroughIt()
    {
        // Arrange
        var subject = new EditOperationTestSubject(CreateContext()) { IsLocked = true };

        // Act
        var canInvoke = FixedPermissions.Unrestricted.CanInvokeEditOperation(subject);

        // Assert
        Assert.False(canInvoke);
    }

    [Fact]
    public void WhenTheEditOperationIsNotBrowsableOrMissing_ThenNoViewerMaySaveThroughIt()
    {
        // Arrange
        var notBrowsable = new NoMethodsSubject(CreateContext());
        AddOperation(notBrowsable.TryGetRegisteredSubject()!, "Save", OperationPurpose.Edit, position: 0, isBrowsable: false);
        var withoutEditOperation = new MethodExtTestSubject(CreateContext());

        // Act
        var canInvokeNotBrowsable = FixedPermissions.Unrestricted.CanInvokeEditOperation(notBrowsable);
        var canInvokeMissing = FixedPermissions.Unrestricted.CanInvokeEditOperation(withoutEditOperation);

        // Assert
        Assert.False(canInvokeNotBrowsable);
        Assert.False(canInvokeMissing);
    }

    [Fact]
    public void WhenASubjectHasConfigurationMembers_ThenNoViewerMaySaveThroughItsEditOperation()
    {
        // Arrange
        var configured = new ConfiguredEditOperationTestSubject(CreateContext());
        var unconfigured = new EditOperationTestSubject(CreateContext());

        // Act
        var canSaveConfigured = FixedPermissions.Unrestricted.CanSaveThroughEditOperation(configured);
        var canSaveUnconfigured = FixedPermissions.Unrestricted.CanSaveThroughEditOperation(unconfigured);

        // Assert
        Assert.True(FixedPermissions.Unrestricted.CanInvokeEditOperation(configured));
        Assert.False(canSaveConfigured);
        Assert.True(canSaveUnconfigured);
    }

    [Fact]
    public void WhenMethodsWithAPurposeAreExcluded_ThenGetAllMethodsReturnsOnlyTheOtherMethodsInOrder()
    {
        // Arrange
        var registered = new NoMethodsSubject(CreateContext()).TryGetRegisteredSubject()!;
        AddOperation(registered, "Second", OperationPurpose.None, position: 2);
        AddOperation(registered, "Remove", OperationPurpose.Delete, position: 0);
        AddOperation(registered, "First", OperationPurpose.None, position: 1);

        // Act
        var all = registered.GetAllMethods(browsableOnly: true);
        var withoutPurpose = registered.GetAllMethods(browsableOnly: true, excludeMethodsWithPurpose: true);

        // Assert
        Assert.Equal(new[] { "Remove", "First", "Second" }, all.Select(method => method.Title));
        Assert.Equal(new[] { "First", "Second" }, withoutPurpose.Select(method => method.Title));
    }

    private static void AddOperation(
        RegisteredSubject registered, string name, OperationPurpose purpose, int position,
        bool isBrowsable = true)
    {
        var operation = new MethodMetadata(_ => null)
        {
            Kind = MethodKind.Operation,
            Purpose = purpose,
            PropertyName = name,
            Title = name,
            Position = position,
            IsBrowsable = isBrowsable,
        };

        registered.AddProperty(name, typeof(MethodMetadata), _ => operation, null);
    }

    private static IInterceptorSubjectContext CreateContext()
    {
        return InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(
                () => new MethodPropertyInitializer(),
                handler => handler is MethodPropertyInitializer)
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
    }

    [Fact]
    public void GetAllMethods_ReturnsAllMethodMetadata_OrderedByPosition()
    {
        // Arrange
        var context = CreateContext();
        var subject = new MethodExtTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;

        // Act
        var methods = registered.GetAllMethods(browsableOnly: true);

        // Assert
        Assert.Equal(3, methods.Count);
        Assert.Equal("First", methods[0].Title);
        Assert.Equal("Second", methods[1].Title);
        Assert.Equal("Third", methods[2].Title);
    }

    [Fact]
    public void GetAllMethods_IncludesDynamicallyAddedMethodMetadata()
    {
        // Arrange
        var context = CreateContext();
        var subject = new MethodExtTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;

        var dynamicMetadata = new MethodMetadata(_ => Task.CompletedTask)
        {
            Title = "Dynamic",
            Kind = MethodKind.Operation,
            PropertyName = "DynamicOp",
            Position = 0,
        };
        registered.AddProperty("DynamicOp", typeof(MethodMetadata), _ => dynamicMetadata, null);

        // Act
        var methods = registered.GetAllMethods(browsableOnly: true);

        // Assert — dynamic method should appear first (Position = 0) alongside the 3 attribute-based methods
        Assert.Equal(4, methods.Count);
        Assert.Equal("Dynamic", methods[0].Title);
    }

    [Fact]
    public void WhenMethodHasAnIsEnabledAttribute_ThenItsValueSaysWhetherTheMethodIsEnabled()
    {
        // Arrange
        var subject = new EnabledMethodTestSubject(CreateContext());
        var start = subject.TryGetRegisteredSubject()!.TryGetProperty("Start")!;

        // Act
        var isEnabledWhileStopped = start.IsMethodEnabled();
        subject.IsRunning = true;
        var isEnabledWhileRunning = start.IsMethodEnabled();

        // Assert
        Assert.True(isEnabledWhileStopped);
        Assert.False(isEnabledWhileRunning);
    }

    [Fact]
    public void WhenMethodHasNoIsEnabledAttribute_ThenItIsEnabled()
    {
        // Arrange
        var subject = new EnabledMethodTestSubject(CreateContext());
        var reset = subject.TryGetRegisteredSubject()!.TryGetProperty("Reset")!;

        // Act
        var isEnabled = reset.IsMethodEnabled();

        // Assert
        Assert.True(isEnabled);
    }

    [Fact]
    public void WhenIsEnabledAttributeHoldsNoBoolean_ThenTheMethodIsEnabled()
    {
        // Arrange
        var subject = new EnabledMethodTestSubject(CreateContext());
        var stop = subject.TryGetRegisteredSubject()!.TryGetProperty("Stop")!;

        // Act
        var isEnabled = stop.IsMethodEnabled();

        // Assert
        Assert.True(isEnabled);
    }

    [Theory]
    [InlineData("Not now.", false)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public void WhenMethodHasOnlyADisabledReasonAttribute_ThenItIsDisabledWhileTheReasonIsSet(string? reason, bool expected)
    {
        // Arrange
        var reset = new EnabledMethodTestSubject(CreateContext()).TryGetRegisteredSubject()!.TryGetProperty("Reset")!;
        reset.AddAttribute<string?>(KnownAttributes.DisabledReason, _ => reason);

        // Act
        var isEnabled = reset.IsMethodEnabled();

        // Assert
        Assert.Equal(expected, isEnabled);
    }

    [Fact]
    public void WhenAPropertyHoldsAMethod_ThenTryGetMethodMetadataReturnsIt()
    {
        // Arrange
        var registered = new MethodExtTestSubject(CreateContext()).TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty("First")!;

        // Act
        var metadata = property.TryGetMethodMetadata();

        // Assert
        Assert.NotNull(metadata);
        Assert.Equal("First", metadata.Title);
    }

    [Fact]
    public void WhenAPropertyTypeCannotHoldAMethod_ThenTryGetMethodMetadataReturnsNullWithoutReadingTheValue()
    {
        // Arrange
        var registered = new MethodDiscoveryGetterSubject(CreateContext()).TryGetRegisteredSubject()!;
        var unavailable = registered.TryGetProperty(nameof(MethodDiscoveryGetterSubject.UnavailableValue))!;
        var objectMethod = registered.TryGetProperty(nameof(MethodDiscoveryGetterSubject.ObjectMethod))!;

        // Act
        var unavailableMetadata = unavailable.TryGetMethodMetadata();
        var objectMetadata = objectMethod.TryGetMethodMetadata();

        // Assert
        Assert.Null(unavailableMetadata);
        Assert.Equal("Object", objectMetadata?.Title);
    }

    [Fact]
    public void WhenOnlyBrowsableMethodsAreListed_ThenTheMethodsThatAreNotBrowsableAreLeftOut()
    {
        // Arrange
        var registered = new BrowsableMethodTestSubject(CreateContext()).TryGetRegisteredSubject()!;

        // Act
        var browsable = registered.GetAllMethods(browsableOnly: true);
        var all = registered.GetAllMethods(browsableOnly: false);

        // Assert
        Assert.Equal(new[] { "Everywhere" }, browsable.Select(method => method.Title));
        Assert.Equal(new[] { "Everywhere", "Not Browsable" }, all.Select(method => method.Title));
    }
}

[InterceptorSubject]
public partial class EditOperationTestSubject
{
    public partial bool IsLocked { get; set; }

    [Derived]
    [PropertyAttribute("Save", KnownAttributes.IsEnabled)]
    public bool IsSaveEnabled => !IsLocked;

    [Operation(Title = "Save", Purpose = OperationPurpose.Edit)]
    public void Save(string label) { }
}

[InterceptorSubject]
public partial class ConfiguredEditOperationTestSubject
{
    [Configuration]
    public partial string? Label { get; set; }

    [Operation(Title = "Save", Purpose = OperationPurpose.Edit)]
    public void Save(string label) => Label = label;
}

[InterceptorSubject]
public partial class BrowsableMethodTestSubject
{
    [Operation(Title = "Everywhere", Position = 1)]
    public void Everywhere() { }

    [Operation(Title = "Not Browsable", Position = 2)]
    [Browsable(false)]
    public void NotBrowsable() { }
}

[InterceptorSubject]
public partial class MethodExtTestSubject
{
    [Operation(Title = "First", Position = 1)]
    public Task FirstAsync() => Task.CompletedTask;

    [Operation(Title = "Second", Position = 2)]
    public Task SecondAsync() => Task.CompletedTask;

    [Query(Title = "Third", Position = 3)]
    public Task<string> ThirdAsync() => Task.FromResult("result");
}

public interface IMethodDiscoveryMarker;

public sealed class MethodDiscoveryMetadata : MethodMetadata, IMethodDiscoveryMarker
{
    public MethodDiscoveryMetadata() : base(_ => Task.CompletedTask) { }
}

[InterceptorSubject]
public partial class MethodDiscoveryGetterSubject
{
    public int UnavailableValue => throw new InvalidOperationException("Value is not ready");

    public object ObjectMethod { get; } = new MethodMetadata(_ => Task.CompletedTask)
    {
        Title = "Object", Position = 0, Kind = MethodKind.Operation
    };

    public IMethodDiscoveryMarker InterfaceMethod { get; } = new MethodDiscoveryMetadata
    {
        Title = "Interface", Position = 1, Kind = MethodKind.Query
    };

    public MethodDiscoveryMetadata SubclassMethod { get; } = new()
    {
        Title = "Subclass", Position = 2, Kind = MethodKind.Operation
    };
}

[InterceptorSubject]
public partial class EnabledMethodTestSubject
{
    public partial bool IsRunning { get; set; }

    [Derived]
    [PropertyAttribute("Start", KnownAttributes.IsEnabled)]
    public bool Start_IsEnabled => !IsRunning;

    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public partial string? Stop_IsEnabled { get; set; }

    [Operation(Title = "Start")]
    public void Start() => IsRunning = true;

    [Operation(Title = "Stop")]
    public void Stop() => IsRunning = false;

    [Operation(Title = "Reset")]
    public Task ResetAsync() => Task.CompletedTask;
}
