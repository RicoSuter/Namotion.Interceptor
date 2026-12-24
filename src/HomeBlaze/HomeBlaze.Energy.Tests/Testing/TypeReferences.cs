using System.Reflection;
using System.Reflection.Emit;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// The types that the code of an assembly uses: in declarations and in the bodies of all methods, with those that the compiler generates for lambdas and
/// async methods.
/// </summary>
internal static class TypeReferences
{
    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<int, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => (int)(ushort)code.Value);

    /// <summary>
    /// Gets each type of the assembly that is declared in a namespace with the types that it and its nested types use.
    /// </summary>
    public static IReadOnlyDictionary<Type, HashSet<Type>> Get(Assembly assembly) => assembly.GetTypes()
        .GroupBy(GetDeclaringType)
        .ToDictionary(group => group.Key, group => group.SelectMany(GetDirect).SelectMany(Expand).ToHashSet());

    /// <summary>
    /// Gets the types of the assembly, as in <see cref="Get"/>, whose code uses a method or property of one of some types.
    /// </summary>
    public static IEnumerable<Type> GetUsers(Assembly assembly, string member, params Type[] declaringTypes) => assembly.GetTypes()
        .Where(type => GetMethods(type).SelectMany(GetMembers).Any(used => used?.Name == member && declaringTypes.Contains(used.DeclaringType)))
        .Select(GetDeclaringType)
        .Distinct();

    /// <summary>
    /// Gets the members of a type that the code of other types uses, with the type and the method that use them.
    /// </summary>
    public static IEnumerable<(string Member, Type User, string Method)> GetUses(Assembly assembly, Type used) =>
        from type in assembly.GetTypes()
        let user = GetDeclaringType(type)
        where user != used
        from method in GetMethods(type)
        from member in GetMembers(method)
        where member?.DeclaringType == used
        select (member.Name, user, GetSourceName(type, method));

    // The compiler moves the code of lambdas and async methods to <Name>b__0 and <Name>d__0.
    private static string GetSourceName(Type type, MethodBase method)
    {
        var name = method.Name.StartsWith('<') ? method.Name : type.Name;
        return name.StartsWith('<') && name.IndexOf('>', StringComparison.Ordinal) is > 1 and var end ? name[1..end] : method.Name;
    }

    private static Type GetDeclaringType(Type type) => type.DeclaringType is { } declaring ? GetDeclaringType(declaring) : type;

    private static IEnumerable<Type?> GetDirect(Type type)
    {
        IEnumerable<Type?> types =
        [
            type.BaseType,
            .. type.GetInterfaces(),
            .. type.GetFields(AllMembers).Select(field => field.FieldType),
            .. type.GetMethods(AllMembers).Select(method => method.ReturnType)
        ];
        return types.Concat(GetMethods(type).SelectMany(GetDirect));
    }

    private static IEnumerable<Type?> GetDirect(MethodBase method)
    {
        foreach (var parameter in method.GetParameters())
        {
            yield return parameter.ParameterType;
        }

        if (method.GetMethodBody() is not { } body)
        {
            yield break;
        }

        foreach (var local in body.LocalVariables)
        {
            yield return local.LocalType;
        }

        foreach (var member in GetMembers(method))
        {
            yield return member as Type;
            yield return member?.DeclaringType;
            foreach (var argument in member is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericArguments() : [])
            {
                yield return argument;
            }
        }
    }

    private static IEnumerable<MethodBase> GetMethods(Type type) => type.GetMethods(AllMembers).Concat<MethodBase>(type.GetConstructors(AllMembers));

    private static IEnumerable<MemberInfo?> GetMembers(MethodBase method) =>
        method.GetMethodBody() is { } body ? GetTokens(body.GetILAsByteArray()!).Select(token => Resolve(method, token)) : [];

    private static MemberInfo? Resolve(MethodBase method, int token) => method.Module.ResolveMember(
        token,
        method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null,
        method.IsGenericMethod ? method.GetGenericArguments() : null);

    private static IEnumerable<int> GetTokens(byte[] code)
    {
        for (var position = 0; position < code.Length;)
        {
            var value = (int)code[position++];
            if (value == 0xFE)
            {
                value = (value << 8) | code[position++];
            }

            var operand = OpCodesByValue[value].OperandType;
            if (operand is OperandType.InlineField or OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineType)
            {
                yield return BitConverter.ToInt32(code, position);
            }

            position += operand switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(code, position),
                _ => 4
            };
        }
    }

    // A generic type, an array or a reference also uses the types inside.
    private static IEnumerable<Type> Expand(Type? type)
    {
        if (type is null)
        {
            return [];
        }

        var inner = type.HasElementType ? [type.GetElementType()!] : type.GetGenericArguments();
        return inner.SelectMany(Expand).Prepend(type.IsGenericType ? type.GetGenericTypeDefinition() : type);
    }
}
