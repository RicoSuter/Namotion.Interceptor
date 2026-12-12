using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services.Metadata;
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

            var type = change.Subject.GetType();
            var discoveredMethods = new HashSet<string>();
            var typeMethods = MethodsBySubjectType.GetValue(type, static type => new SubjectTypeMethods(type));

            // Discover methods from the concrete type
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                TryRegisterMethod(registeredSubject, change.Subject, method, discoveredMethods, typeMethods);
            }

            // Discover methods from interfaces (for default interface implementations or attribute on interface)
            foreach (var interfaceType in type.GetInterfaces())
            {
                foreach (var method in interfaceType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    TryRegisterMethod(registeredSubject, change.Subject, method, discoveredMethods, typeMethods);
                }
            }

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

    private static void TryRegisterMethod(
        Namotion.Interceptor.Registry.Abstractions.RegisteredSubject registeredSubject,
        Namotion.Interceptor.IInterceptorSubject subject,
        MethodInfo method,
        HashSet<string> discoveredMethods,
        SubjectTypeMethods typeMethods)
    {
        // Skip if already discovered — deduplicates by name (overloaded methods register only once)
        if (discoveredMethods.Contains(method.Name))
            return;

        var operationAttribute = method.GetCustomAttribute<OperationAttribute>();
        var queryAttribute = method.GetCustomAttribute<QueryAttribute>();

        SubjectMethodAttribute? attribute = null;
        MethodKind kind;

        if (operationAttribute != null)
        {
            attribute = operationAttribute;
            kind = MethodKind.Operation;
        }
        else if (queryAttribute != null)
        {
            attribute = queryAttribute;
            kind = MethodKind.Query;
        }
        else
        {
            return;
        }

        discoveredMethods.Add(method.Name);

        var propertyName = MethodMetadata.GetPropertyName(method.Name);

        if (registeredSubject.TryGetProperty(propertyName)?.GetValue() is MethodMetadata)
        {
            return;
        }

        var resultType = GetUnwrappedResultType(method.ReturnType);
        var traits = typeMethods.GetTraits(method);

        // A query that implements or overrides an operation requiring confirmation, administration or a user interface
        // runs as that operation, so it cannot be invoked as a query either.
        if (traits.RequiresConfirmation || traits.RequiresAdministration || traits.RequiresUserInterface)
        {
            kind = MethodKind.Operation;
        }

        if (kind == MethodKind.Operation && traits.IsUnfiltered)
        {
            throw new InvalidOperationException(
                $"The method '{method.DeclaringType?.FullName}.{method.Name}' of '{subject.GetType().FullName}' runs as an operation but " +
                "is, implements or overrides a query marked IsUnfiltered. An unfiltered method must be a query: mark it [Query] and " +
                "do not combine it with an operation that requires confirmation, administration or a user interface.");
        }

        var metadata = new MethodMetadata(subject, method)
        {
            Kind = kind,
            PropertyName = propertyName,
            Title = attribute.Title ?? propertyName,
            Description = attribute.Description,
            Icon = attribute.Icon,
            Position = attribute.Position,
            Category = traits.Category,
            RequiresConfirmation = traits.RequiresConfirmation,
            RequiresAdministration = traits.RequiresAdministration,
            RequiresUserInterface = traits.RequiresUserInterface,
            IsUnfiltered = traits.IsUnfiltered,
            Purpose = GetPurpose(operationAttribute, traits.Parameters),
            IsBrowsable = traits.IsBrowsable,
            Parameters = traits.Parameters,
            ResultType = resultType,
        };

        registeredSubject.AddProperty(
            propertyName,
            typeof(MethodMetadata),
            _ => metadata,
            null,
            [.. method.GetCustomAttributes<Attribute>()]);
    }

    // The Delete button runs its operation without an input dialog, so a delete operation that takes input has no purpose.
    private static OperationPurpose GetPurpose(OperationAttribute? attribute, MethodParameter[] parameters) =>
        attribute is null ? OperationPurpose.None :
        attribute.Purpose == OperationPurpose.Delete && Array.Exists(parameters, parameter => parameter.RequiresInput) ? OperationPurpose.None :
        attribute.Purpose;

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
        string? Category, bool RequiresConfirmation, bool RequiresAdministration, bool RequiresUserInterface, bool IsUnfiltered,
        MethodParameter[] Parameters, bool IsBrowsable);

    /// <summary>The interface maps of a subject type and the traits of its methods, computed once per method.</summary>
    private sealed class SubjectTypeMethods
    {
        private readonly InterfaceMapping[] _interfaceMaps;
        private readonly ConcurrentDictionary<MethodInfo, MethodTraits> _traits = new();

        public SubjectTypeMethods(Type subjectType)
        {
            _interfaceMaps = Array.ConvertAll(subjectType.GetInterfaces(), subjectType.GetInterfaceMap);
        }

        public MethodTraits GetTraits(MethodInfo method) =>
            _traits.GetOrAdd(method, static (method, self) => self.FindTraits(method), this);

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
                Requires(method, classMethod, implementedMethods, static candidate => candidate.GetCustomAttribute<OperationAttribute>() is { RequiresConfirmation: true }),
                Requires(method, classMethod, implementedMethods, static candidate => candidate.GetCustomAttribute<OperationAttribute>() is { RequiresAdministration: true }),
                Requires(method, classMethod, implementedMethods, static candidate => candidate.GetCustomAttribute<OperationAttribute>() is { RequiresUserInterface: true }),
                Requires(method, classMethod, implementedMethods, static candidate => candidate.GetCustomAttribute<QueryAttribute>() is { IsUnfiltered: true }),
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
                    Unit = operationParameterAttribute is { Unit: not StateUnit.Default } ? operationParameterAttribute.Unit : null,
                    Editor = operationParameterAttribute?.Editor,
                    InitialValueProperty = operationParameterAttribute?.InitialValueProperty,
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
            MethodInfo method, MethodInfo? classMethod, List<MethodInfo> implementedMethods, Predicate<MethodInfo> requiredBy) =>
            requiredBy(method) ||
            (classMethod is not null && AnyOverriddenMethodRequires(classMethod, requiredBy)) ||
            implementedMethods.Exists(requiredBy);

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
