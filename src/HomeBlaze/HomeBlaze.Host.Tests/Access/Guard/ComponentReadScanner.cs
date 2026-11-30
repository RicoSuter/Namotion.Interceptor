using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components.Rendering;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>A read of a subject that no checked helper checks.</summary>
/// <param name="Reader">The type whose code reads, the outermost one for a nested type, such as that of a lambda.</param>
/// <param name="SubjectType">The subject class or interface that is read.</param>
/// <param name="Member">The name of the property, or of the method followed by parentheses.</param>
internal readonly record struct UncheckedRead(Type Reader, Type SubjectType, string Member)
{
    public override string ToString() => $"{Reader.Name} reads {SubjectType.Name}.{Member}";
}

/// <summary>
/// Finds the unchecked reads of a component: those of its own methods and of its base classes, and, followed from there,
/// those of the methods it calls and of the components it renders.
/// </summary>
/// <param name="assemblies">The assemblies whose code is followed.</param>
/// <param name="subjectTypes">The types whose members are members of subjects.</param>
/// <param name="isFollowed">Whether the code of a type of the assemblies is followed, asked with the outermost type.</param>
internal sealed class ComponentReadScanner(IReadOnlySet<Assembly> assemblies, SubjectTypes subjectTypes, Func<Type, bool> isFollowed)
{
    private const BindingFlags DeclaredMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private readonly Dictionary<MethodBase, UncheckedRead[]> _readsByMethod = [];

    /// <summary>Gets the unchecked reads of the component.</summary>
    public IReadOnlySet<UncheckedRead> FindUncheckedReads(Type component)
    {
        var reads = new HashSet<UncheckedRead>();
        var visited = new HashSet<MethodBase>();
        var methods = new Queue<MethodBase>(GetMethods(component));
        while (methods.TryDequeue(out var method))
        {
            if (!visited.Add(method))
            {
                continue;
            }

            reads.UnionWith(GetReads(method));
            foreach (var used in GetUsedMethods(method))
            {
                methods.Enqueue(used);
            }
        }

        return reads;
    }

    private UncheckedRead[] GetReads(MethodBase method)
    {
        if (!_readsByMethod.TryGetValue(method, out var reads))
        {
            reads = [.. new MethodReadScan(method, subjectTypes).FindUncheckedReads()
                .Select(read => new UncheckedRead(GetOutermostType(method.DeclaringType!), read.SubjectType, read.Member))];
            _readsByMethod.Add(method, reads);
        }

        return reads;
    }

    private IEnumerable<MethodBase> GetUsedMethods(MethodBase method)
    {
        // The code of an async method or an iterator is in the type of its state machine.
        if (method.GetCustomAttribute<StateMachineAttribute>() is { StateMachineType: var stateMachine })
        {
            foreach (var stateMachineMethod in stateMachine.GetMethods(DeclaredMembers))
            {
                yield return stateMachineMethod;
            }
        }

        foreach (var used in MethodInstruction.Decode(method).Values.Select(instruction => instruction.Operand).OfType<MethodBase>())
        {
            if (used.DeclaringType == typeof(RenderTreeBuilder) && used is { Name: nameof(RenderTreeBuilder.OpenComponent), IsGenericMethod: true })
            {
                foreach (var childMethod in GetMethods(SubjectTypes.GetDefinition(used.GetGenericArguments()[0])))
                {
                    yield return childMethod;
                }
            }
            else if (used.DeclaringType is { } type && IsFollowed(type) && !subjectTypes.Contains(type))
            {
                yield return type.Module.ResolveMethod(used.MetadataToken)!;
            }
        }
    }

    private IEnumerable<MethodBase> GetMethods(Type component)
    {
        for (var type = component; type is not null && IsFollowed(type); type = type.BaseType)
        {
            var definition = SubjectTypes.GetDefinition(type);
            foreach (var method in definition.GetMethods(DeclaredMembers).Concat<MethodBase>(definition.GetConstructors(DeclaredMembers)))
            {
                yield return method;
            }
        }
    }

    private bool IsFollowed(Type type) => assemblies.Contains(type.Assembly) && isFollowed(GetOutermostType(type));

    private static Type GetOutermostType(Type type) => type.DeclaringType is { } declaringType ? GetOutermostType(declaringType) : type;
}
