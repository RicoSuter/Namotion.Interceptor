using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Display;
using Namotion.Interceptor.Expressions;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Display;

public class ValueBindingTests
{
    private static IInterceptorSubjectContext CreateContext()
    {
        return InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
    }

    [Fact]
    public void WhenPropertyHoldsAPlainValue_ThenValueIsBoundAndItsOwnerIsTheSubject()
    {
        // Arrange
        var charger = new BindingCharger(CreateContext()) { IsCharging = true };
        var property = charger.TryGetRegisteredProperty(nameof(BindingCharger.IsCharging))!;

        // Act
        var binding = ValueBinding.FromProperty(property, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(property, binding.Property);
        Assert.Equal(true, binding.Value);
        Assert.Same(charger, binding.Subject);
    }

    [Fact]
    public void WhenPropertyIsASubjectReference_ThenTheReferencedSubjectIsBoundAndNoValue()
    {
        // Arrange
        var context = CreateContext();
        var session = new BindingSession(context) { Energy = 12m };
        var charger = new BindingCharger(context) { Session = session };
        var property = charger.TryGetRegisteredProperty(nameof(BindingCharger.Session))!;

        // Act
        var binding = ValueBinding.FromProperty(property, FixedPermissions.Unrestricted);
        var fromResult = ValueBinding.FromExpressionValue(ExpressionValue.FromProperty(property, session));

        // Assert
        Assert.Null(binding.Value);
        Assert.Same(session, binding.Subject);
        Assert.Null(fromResult.Value);
        Assert.Same(session, fromResult.Subject);
    }

    [Fact]
    public void WhenSubjectReferenceIsNull_ThenNoSubjectIsBound()
    {
        // Arrange
        var charger = new BindingCharger(CreateContext());
        var property = charger.TryGetRegisteredProperty(nameof(BindingCharger.Session))!;

        // Act
        var binding = ValueBinding.FromProperty(property, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(binding.Subject);
        Assert.Null(binding.Value);
    }

    [Fact]
    public void WhenPropertyIsAStateOfAnyType_ThenItsValueIsBoundAlthoughItsTypeCouldHoldASubject()
    {
        // Arrange
        var subject = new BindingResult(CreateContext()) { Result = 5m };
        var property = subject.TryGetRegisteredProperty(nameof(BindingResult.Result))!;

        // Act
        var binding = ValueBinding.FromProperty(property, FixedPermissions.Unrestricted);
        var fromResult = ValueBinding.FromExpressionValue(ExpressionValue.FromProperty(property, 5m));

        // Assert
        Assert.Equal(5m, binding.Value);
        Assert.Same(subject, binding.Subject);
        Assert.Equal(5m, fromResult.Value);
        Assert.Same(subject, fromResult.Subject);
    }

    [Fact]
    public void WhenAStateOfAnyTypeHoldsASubject_ThenTheSubjectIsBound()
    {
        // Arrange
        var context = CreateContext();
        var session = new BindingSession(context);
        var property = new BindingResult(context) { Result = session }.TryGetRegisteredProperty(nameof(BindingResult.Result))!;

        // Act
        var binding = ValueBinding.FromProperty(property, FixedPermissions.Unrestricted);
        var fromResult = ValueBinding.FromExpressionValue(ExpressionValue.FromProperty(property, session));

        // Assert
        Assert.Same(session, binding.Subject);
        Assert.Null(binding.Value);
        Assert.Same(session, fromResult.Subject);
        Assert.Null(fromResult.Value);
    }

    [Fact]
    public void WhenResultHasNoProperty_ThenOnlyItsValueIsBound()
    {
        // Act
        var binding = ValueBinding.FromExpressionValue(ExpressionValue.FromBoolean(false));

        // Assert
        Assert.Equal(false, binding.Value);
        Assert.Null(binding.Subject);
        Assert.Null(binding.Property);
    }

    [Fact]
    public void WhenResultIsASubjectWithoutAProperty_ThenTheSubjectIsBoundAndNoValue()
    {
        // Arrange
        var charger = new BindingCharger(CreateContext());

        // Act
        var binding = ValueBinding.FromExpressionValue(ExpressionValue.FromValue(charger));

        // Assert
        Assert.Same(charger, binding.Subject);
        Assert.Null(binding.Value);
        Assert.Null(binding.Property);
    }
}

[InterceptorSubject]
public partial class BindingCharger
{
    public partial bool IsCharging { get; set; }

    public partial BindingSession? Session { get; set; }
}

[InterceptorSubject]
public partial class BindingSession
{
    public partial decimal Energy { get; set; }
}

[InterceptorSubject]
public partial class BindingResult
{
    [State]
    public partial object? Result { get; set; }
}
