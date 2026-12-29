using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Lifecycle;

/// <summary>
/// Lifecycle handler that creates virtual properties for [Operation] and [Query] methods.
/// Each method is stored as a MethodMetadata value with full metadata and InvokeAsync capability.
/// </summary>
public class MethodPropertyInitializer : ILifecycleHandler
{
    // Per subject type, as the class method that implements an interface method decides. Weak, so that the types of
    // an unloaded plugin are not kept alive.
    private static readonly ConditionalWeakTable<Type, SubjectTypeMethods> MethodsBySubjectType = new();

    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (change.IsContextAttach)
        {
            var registeredSubject = change.Subject.TryGetRegisteredSubject()
                ?? throw new InvalidOperationException("Subject not registered");

            var methods = MethodsBySubjectType.GetValue(change.Subject.GetType(), static type => new SubjectTypeMethods(type)).Methods;
            registeredSubject.AddProperties(
            [
                .. methods
                    .Where(method => registeredSubject.TryGetProperty(method.PropertyName)?.GetValue() is not MethodMetadata)
                    .Select(method => method.CreateProperty(change.Subject))
            ]);

            // After the own methods, so that a provider sees them.
            AddProvidedMethods(registeredSubject);
        }
        else if (change.IsPropertyReferenceAdded &&
                 change.Property is { } addedProperty &&
                 change.Subject.TryGetRegisteredSubject() is { } referencedSubject &&
                 referencedSubject.Parents is [var firstParent, ..] &&
                 firstParent.Property.Reference.Equals(addedProperty) &&
                 Equals(firstParent.Index, change.Index))
        {
            // A subject created with a context attaches to it before a parent holds it, so the parent is known only now.
            // Only the first parent counts, as the chain of parents follows no other.
            AddProvidedMethods(referencedSubject);
        }
        else if (change.IsPropertyReferenceRemoved &&
                 change.Subject.TryGetRegisteredSubject() is { Parents.Length: > 0 } remainingSubject)
        {
            // The first parent may have been the removed one, which makes the next parent the first.
            AddProvidedMethods(remainingSubject);
        }
    }

    // The purpose maps to a control without an input dialog, so an operation that takes input has none.
    private static OperationPurpose GetPurpose(OperationAttribute? attribute, MethodParameter[] parameters) =>
        attribute is not null && !Array.Exists(parameters, parameter => parameter.RequiresInput)
            ? attribute.Purpose
            : OperationPurpose.None;

    private static void AddProvidedMethods(RegisteredSubject registeredSubject)
    {
        foreach (var current in new FirstParentChain(registeredSubject))
        {
            if (!ReferenceEquals(current, registeredSubject) && current.Subject is IChildMethodProvider provider)
            {
                provider.AddMethods(registeredSubject.Subject);
                return;
            }
        }
    }

    private static Type? GetUnwrappedResultType(Type returnType)
    {
        if (returnType == typeof(void))
            return null;

        if (returnType == typeof(Task))
            return null;

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            return returnType.GetGenericArguments()[0];

        return returnType;
    }

    /// <summary>
    /// The traits of a discovered method of one subject type.
    /// </summary>
    private readonly record struct MethodTraits(
        string? Category, bool RequiresConfirmation, bool RequiresUserInterface, MethodParameter[] Parameters, bool IsBrowsable);

    /// <summary>
    /// A discovered method of one subject type.
    /// </summary>
    private sealed record SubjectTypeMethod(MethodInfo Method, string PropertyName, SubjectMethodAttribute Attribute, MethodTraits Traits)
    {
        private readonly Type? _resultType = GetUnwrappedResultType(Method.ReturnType);
        private readonly Attribute[] _attributes = [.. Method.GetCustomAttributes<Attribute>()];

        public SubjectPropertyDefinition CreateProperty(IInterceptorSubject subject)
        {
            var operationAttribute = Attribute as OperationAttribute;
            var metadata = new MethodMetadata(subject, Method)
            {
                // A query that implements or overrides an operation requiring confirmation or a user interface runs as that
                // operation, so it cannot be invoked as a query either.
                Kind = operationAttribute is not null || Traits.RequiresConfirmation || Traits.RequiresUserInterface
                    ? MethodKind.Operation
                    : MethodKind.Query,
                PropertyName = PropertyName,
                Title = Attribute.Title ?? PropertyName,
                Description = Attribute.Description,
                Icon = Attribute.Icon,
                Position = Attribute.Position,
                Category = Traits.Category,
                RequiresConfirmation = Traits.RequiresConfirmation,
                RequiresUserInterface = Traits.RequiresUserInterface,
                Purpose = GetPurpose(operationAttribute, Traits.Parameters),
                IsBrowsable = Traits.IsBrowsable,
                Parameters = Traits.Parameters,
                ResultType = _resultType,
            };

            return new SubjectPropertyDefinition(PropertyName, typeof(MethodMetadata), _ => metadata, null, _attributes);
        }
    }

    /// <summary>The discovered methods of a subject type, computed once.</summary>
    private sealed class SubjectTypeMethods
    {
        private readonly InterfaceMapping[] _interfaceMaps;

        public SubjectTypeMethods(Type subjectType)
        {
            var interfaces = subjectType.GetInterfaces();
            _interfaceMaps = Array.ConvertAll(interfaces, subjectType.GetInterfaceMap);

            // The interfaces after the concrete type, for default interface implementations and attributes on an interface.
            Methods = [.. interfaces
                .Prepend(subjectType)
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                .Select(TryCreateMethod)
                .OfType<SubjectTypeMethod>()
                .DistinctBy(method => method.PropertyName)];
        }

        /// <summary>One method per property name: overloaded methods register only once.</summary>
        public SubjectTypeMethod[] Methods { get; }

        private SubjectTypeMethod? TryCreateMethod(MethodInfo method)
        {
            var attribute = method.GetCustomAttribute<OperationAttribute>() ?? (SubjectMethodAttribute?)method.GetCustomAttribute<QueryAttribute>();
            if (attribute is null)
            {
                return null;
            }

            var propertyName = method.Name.EndsWith("Async", StringComparison.Ordinal)
                ? method.Name[..^5]
                : method.Name;

            return new SubjectTypeMethod(method, propertyName, attribute, FindTraits(method));
        }

        private MethodTraits FindTraits(MethodInfo method)
        {
            var isInterfaceMethod = method.DeclaringType is { IsInterface: true };

            // The method that runs: the method itself, or what implements the interface method, which may be the
            // interface method itself, an explicit implementation or a class method.
            var implementation = isInterfaceMethod ? FindImplementation(method) ?? method : method;
            var implementedMethods = GetImplementedInterfaceMethods(implementation);

            // An explicit implementation is not a public class method, so the interface method decides for it.
            var classMethod = implementation is { IsPublic: true, DeclaringType.IsInterface: false } ? implementation : null;

            var isBrowsable = !IsNotBrowsable(method) &&
                (classMethod is null || !IsNotBrowsable(classMethod)) &&
                !implementedMethods.Exists(IsNotBrowsable);

            return new MethodTraits(
                FindCategory(method, isInterfaceMethod, classMethod, implementedMethods),
                Requires(method, classMethod, implementedMethods, static attribute => attribute.RequiresConfirmation),
                Requires(method, classMethod, implementedMethods, static attribute => attribute.RequiresUserInterface),
                CreateParameters(method),
                isBrowsable);
        }

        private static bool IsNotBrowsable(MethodInfo method) =>
            method.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false };

        private static MethodParameter[] CreateParameters(MethodInfo method)
        {
            var parameters = method.GetParameters();
            if (parameters.Length == 0)
            {
                return [];
            }

            var nullabilityContext = MemberNullability.TryCreateContext();
            return Array.ConvertAll(parameters, parameter =>
            {
                var operationParameterAttribute = parameter.GetCustomAttribute<OperationParameterAttribute>();
                var isNullable = Nullable.GetUnderlyingType(parameter.ParameterType) != null
                    || MemberNullability.GetWriteState(nullabilityContext, parameter) == NullabilityState.Nullable
                    || parameter is { HasDefaultValue: true, DefaultValue: null };

                return new MethodParameter
                {
                    Name = parameter.Name ?? $"arg{parameter.Position}",
                    Type = parameter.ParameterType,
                    Unit = operationParameterAttribute?.Unit,
                    IsFromServices = parameter.GetCustomAttribute<FromServicesAttribute>() != null,
                    IsRuntimeProvided = parameter.ParameterType == typeof(CancellationToken),
                    IsNullable = isNullable,
                };
            });
        }

        private static string? FindCategory(MethodInfo method, bool isInterfaceMethod, MethodInfo? classMethod, List<MethodInfo> implementedMethods)
        {
            // An attribute decides also when its name is empty, which is how a class method opts out.
            if (classMethod?.GetCustomAttribute<CategoryAttribute>() is { } classCategory)
            {
                return classCategory.GetNormalizedCategory();
            }

            // Before the other interfaces, of which one may declare the same method with another category.
            if (isInterfaceMethod && method.GetCustomAttribute<CategoryAttribute>() is { } ownCategory)
            {
                return ownCategory.GetNormalizedCategory();
            }

            foreach (var implementedMethod in implementedMethods)
            {
                if (implementedMethod.GetCustomAttribute<CategoryAttribute>() is { } interfaceCategory)
                {
                    return interfaceCategory.GetNormalizedCategory();
                }
            }

            return null;
        }

        private static bool Requires(
            MethodInfo method, MethodInfo? classMethod, List<MethodInfo> implementedMethods, Func<OperationAttribute, bool> requirement)
        {
            bool RequiredBy(MethodInfo candidate) =>
                candidate.GetCustomAttribute<OperationAttribute>() is { } attribute && requirement(attribute);

            return RequiredBy(method) ||
                (classMethod is not null && AnyOverriddenMethodRequires(classMethod, RequiredBy)) ||
                implementedMethods.Exists(RequiredBy);
        }

        // Every level, not only the base definition: an intermediate override may add the requirement, and an own
        // attribute on a further override hides the inherited one.
        private static bool AnyOverriddenMethodRequires(MethodInfo method, Predicate<MethodInfo> requirement)
        {
            var baseDefinition = method.GetBaseDefinition();
            var current = method;
            while (!IsSameMethod(current, baseDefinition) && current.DeclaringType?.BaseType is { } baseType)
            {
                var overridden = FindOverriddenMethod(baseType, current, baseDefinition);
                if (overridden is null)
                {
                    return requirement(baseDefinition);
                }

                if (requirement(overridden))
                {
                    return true;
                }

                current = overridden;
            }

            return false;
        }

        // By the slot rather than by the parameter types, which differ between the levels of a generic method because
        // each declares its own type parameters. A new-slot method has another base definition, and reflection lists
        // only the most derived override of a slot, so at most one candidate matches.
        private static MethodInfo? FindOverriddenMethod(Type baseType, MethodInfo method, MethodInfo baseDefinition)
        {
            foreach (var candidate in baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (candidate.Name == method.Name &&
                    candidate.IsVirtual &&
                    IsSameMethod(candidate.GetBaseDefinition(), baseDefinition))
                {
                    return candidate;
                }
            }

            return null;
        }

        private MethodInfo? FindImplementation(MethodInfo interfaceMethod)
        {
            foreach (var map in _interfaceMaps)
            {
                if (map.InterfaceType == interfaceMethod.DeclaringType)
                {
                    var index = Array.FindIndex(map.InterfaceMethods, candidate => IsSameMethod(candidate, interfaceMethod));
                    return index >= 0 ? map.TargetMethods[index] : null;
                }
            }

            return null;
        }

        /// <summary>The interface methods that <paramref name="implementation"/> implements, in the order of the interfaces.</summary>
        private List<MethodInfo> GetImplementedInterfaceMethods(MethodInfo implementation)
        {
            var implementedMethods = new List<MethodInfo>();
            foreach (var map in _interfaceMaps)
            {
                for (var index = 0; index < map.TargetMethods.Length; index++)
                {
                    if (IsSameMethod(map.TargetMethods[index], implementation))
                    {
                        implementedMethods.Add(map.InterfaceMethods[index]);
                    }
                }
            }

            return implementedMethods;
        }

        // Not Equals, which also compares the type the method was read from.
        private static bool IsSameMethod(MethodInfo left, MethodInfo right) =>
            left.MethodHandle == right.MethodHandle && left.DeclaringType == right.DeclaringType;
    }
}
