using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// Finds the unchecked reads of one method, and how it uses the lambdas it creates. Runs its compiled code over every branch
/// on an evaluation stack that holds, in place of data, which reads each value was made from, which lambdas it is a
/// delegate of and its text when it is a constant, until nothing new arrives anywhere.
/// </summary>
internal sealed partial class MethodReadScan(MethodBase method, SubjectTypes subjectTypes)
{
    private const string GetterPrefix = "get_";

    private readonly Dictionary<int, MethodInstruction> _instructions = MethodInstruction.Decode(method);
    private readonly Dictionary<int, StackValue[]> _stacks = [];
    private readonly Queue<int> _offsets = [];
    private readonly HashSet<(Type SubjectType, string Member)> _uncheckedReads = [];
    private readonly HashSet<MethodBase> _getters = [];
    private readonly HashSet<MethodBase> _otherLambdas = [];

    /// <summary>Scans the method.</summary>
    public MethodReads Run()
    {
        if (_instructions.Count > 0)
        {
            RunInstructions();
        }

        return new MethodReads(_uncheckedReads, _getters, _otherLambdas);
    }

    private void RunInstructions()
    {
        Enter(0, []);
        foreach (var clause in method.GetMethodBody()!.ExceptionHandlingClauses)
        {
            if (clause.Flags == ExceptionHandlingClauseOptions.Filter)
            {
                Enter(clause.FilterOffset, [StackValue.Unknown]);
            }

            var hasException = clause.Flags is ExceptionHandlingClauseOptions.Clause or ExceptionHandlingClauseOptions.Filter;
            Enter(clause.HandlerOffset, hasException ? [StackValue.Unknown] : []);
        }

        while (_offsets.TryDequeue(out var offset))
        {
            Run(offset, _instructions[offset]);
        }
    }

    // Runs the instruction at the offset again when its stack brings something new.
    private void Enter(int offset, IEnumerable<StackValue> stack)
    {
        var values = stack.ToArray();
        if (_stacks.TryGetValue(offset, out var known))
        {
            values = [.. known.Zip(values, (first, second) => first.Merge(second))];
            if (known.Zip(values, (first, second) => first.IsSameAs(second)).All(isSame => isSame))
            {
                return;
            }
        }

        _stacks[offset] = values;
        _offsets.Enqueue(offset);
    }

    private void Run(int offset, MethodInstruction instruction)
    {
        var stack = new Stack<StackValue>(_stacks[offset]);
        if (instruction.OpCode == OpCodes.Dup && _instructions[instruction.Next] is { IsTest: true } test)
        {
            // The test of a ?. or ??, after which the value itself goes on.
            Enter(test.Next, stack.Reverse());
            Enter(test.Targets[0], stack.Reverse());
            return;
        }

        Execute(instruction, stack);

        foreach (var target in instruction.Targets)
        {
            Enter(target, instruction.IsLeave ? [] : stack.Reverse());
        }

        if (instruction.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
        {
            Enter(instruction.Next, stack.Reverse());
        }
    }

    private void Execute(MethodInstruction instruction, Stack<StackValue> stack)
    {
        var opCode = instruction.OpCode;
        if (opCode.FlowControl == FlowControl.Call && instruction.Operand is MethodBase called)
        {
            Call(called, opCode == OpCodes.Newobj, stack);
        }
        else if (opCode == OpCodes.Ret)
        {
            Use(Pop(stack, stack.Count));
        }
        else if (opCode == OpCodes.Dup)
        {
            stack.Push(stack.Peek());
        }
        else if (opCode == OpCodes.Pop)
        {
            // What is read and discarded, such as to track the property, shows nothing.
            stack.Pop();
        }
        else if (opCode == OpCodes.Ldftn || opCode == OpCodes.Ldvirtftn)
        {
            if (opCode == OpCodes.Ldvirtftn)
            {
                Use([stack.Pop()]);
            }

            var lambda = (MethodBase)instruction.Operand!;
            stack.Push(StackValue.Unknown with { Lambdas = [lambda.Module.ResolveMethod(lambda.MetadataToken)!] });
        }
        else if (opCode == OpCodes.Stsfld && IsLambdaCache((FieldInfo)instruction.Operand!))
        {
            // The compiler keeps a lambda without captured state in a field, from which it is created only once. The value
            // that goes on is the same delegate, also when it comes from the field.
            stack.Pop();
        }
        else if (instruction.IsConversion || opCode == OpCodes.Ldfld || opCode == OpCodes.Ldflda)
        {
            // A conversion or a field of a value is made from the same reads, so the value stays in its place.
        }
        else if (!instruction.IsLeave)
        {
            ExecuteOther(instruction, stack);
        }
    }

    // What is computed from a read still holds it. What an instruction without a result takes, such as to store it or to
    // branch on it, is used.
    private void ExecuteOther(MethodInstruction instruction, Stack<StackValue> stack)
    {
        if (instruction.Operand is string text)
        {
            stack.Push(StackValue.Unknown with { Text = text });
            return;
        }

        var values = Pop(stack, CountValues(instruction.OpCode.StackBehaviourPop));
        if (CountValues(instruction.OpCode.StackBehaviourPush) == 0)
        {
            Use(values);
            return;
        }

        stack.Push(Combine(values));
    }

    private void Call(MethodBase called, bool isNew, Stack<StackValue> stack)
    {
        var arguments = Pop(stack, called.GetParameters().Length + (called.IsStatic || isNew ? 0 : 1));
        var hasResult = isNew || (called is MethodInfo { ReturnType: var returnType } && returnType != typeof(void));
        var result = GetResult(called, isNew, arguments);

        if (hasResult)
        {
            stack.Push(result);
        }
        else
        {
            Use([result]);
        }
    }

    private StackValue GetResult(MethodBase called, bool isNew, StackValue[] arguments)
    {
        if (IsReadMethod(called))
        {
            UseInReadMethod(called, arguments);
            return StackValue.Unknown;
        }

        if (isNew && called.DeclaringType!.IsSubclassOf(typeof(Delegate)))
        {
            // The arguments are the target and the function, which the delegate is made of.
            Use([arguments[0]]);
            return StackValue.Unknown with { Lambdas = arguments[1].Lambdas };
        }

        if (IsSubjectMember(called, isNew))
        {
            Use(arguments);
            var member = IsGetter(called) ? called.Name[GetterPrefix.Length..] : called.Name + "()";
            return StackValue.Unknown with { Reads = [(SubjectTypes.GetDefinition(called.DeclaringType!), member)] };
        }

        if (called.DeclaringType!.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            return Combine(arguments);
        }

        Use(arguments);
        return StackValue.Unknown;
    }

    private static bool IsGetter(MethodBase called) =>
        !called.IsStatic && called.Name.StartsWith(GetterPrefix, StringComparison.Ordinal) && called.GetParameters().Length == 0;

    private bool IsSubjectMember(MethodBase called, bool isNew)
    {
        if (called.IsStatic || isNew || called.Name.StartsWith("set_", StringComparison.Ordinal))
        {
            return false;
        }

        return subjectTypes.Contains(called.DeclaringType!) ||
            (called.DeclaringType == typeof(RegisteredSubjectProperty) && called.Name == nameof(RegisteredSubjectProperty.GetValue));
    }

    private static bool IsLambdaCache(FieldInfo field) =>
        field.IsStatic && field.Name.StartsWith("<>9__", StringComparison.Ordinal) && field.DeclaringType!.IsDefined(typeof(CompilerGeneratedAttribute));

    private static bool IsReadMethod(MethodBase called) =>
        called.DeclaringType == typeof(UserPermissionsReadExtensions) && called.Name is "Read" or "TryRead" or "ReadSubjects" or "TryReadSubjects";

    // The arguments are the permissions, the subject, the getter, then the fallback or the value given out, and last the
    // source text of the getter, which names the property that is checked before the getter runs. The runtime does not
    // know what the getter reads, so it reads checked only when it is a lambda that reads exactly the property that a
    // constant text names. Read and TryRead check a subject that is the value, not the subjects that a value holds.
    private void UseInReadMethod(MethodBase called, StackValue[] arguments)
    {
        var getter = arguments[2];
        var isChecked = ReadsNamedProperty(getter.Lambdas, arguments[^1].Text) && !GetsHeldSubjects(called);
        (isChecked ? _getters : _otherLambdas).UnionWith(getter.Lambdas);
        Use(getter.Reads);
        Use(arguments.Where((_, index) => index != 2));
    }

    private static bool ReadsNamedProperty(HashSet<MethodBase> lambdas, string? getterText)
    {
        var propertyName = getterText is null ? null : GetPropertyName(getterText);
        return propertyName is not null && lambdas.All(lambda => GetReadProperty(lambda) == propertyName);
    }

    private static string? GetPropertyName(string getterText) =>
        GetterTextPattern().Match(getterText) is { Success: true } match ? match.Groups["property"].Value : null;

    private bool GetsHeldSubjects(MethodBase called)
    {
        if (called.Name is not ("Read" or "TryRead"))
        {
            return false;
        }

        var valueType = called.GetGenericArguments()[1];
        return subjectTypes.ContainsAny(valueType) && !subjectTypes.Contains(valueType);
    }

    // The property that a lambda reads when its body is only that read of its parameter, else null. The compiler emits a
    // lambda as an instance method, of its closure class or of the type, whose first argument is the parameter; a method
    // group is no lambda. The value may be converted, such as to a nullable value when the fallback is null.
    private static string? GetReadProperty(MethodBase lambda)
    {
        if (lambda.IsStatic || !lambda.Name.Contains(">b__", StringComparison.Ordinal))
        {
            return null;
        }

        var instructions = WithoutCoverageHits(MethodInstruction.Decode(lambda).OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList());
        if (instructions is not [var load, var call, .. var conversions, { OpCode.FlowControl: FlowControl.Return }] ||
            !conversions.All(IsValueConversion))
        {
            return null;
        }

        return IsLoadOfFirstParameter(load) && GetCalledGetter(call) is { } getter ? getter.Name[GetterPrefix.Length..] : null;
    }

    // Code coverage, which the tests collect on Linux in CI, inserts a call that records a hit, with its arguments, where a
    // line starts; without the calls and their arguments the body is the one the compiler emitted.
    private static List<MethodInstruction> WithoutCoverageHits(List<MethodInstruction> instructions)
    {
        var index = instructions.Count - 1;
        while (index >= 0)
        {
            if (instructions[index] is { OpCode.FlowControl: FlowControl.Call, Operand: MethodBase called } &&
                called.DeclaringType?.FullName?.StartsWith("Coverlet.", StringComparison.Ordinal) == true)
            {
                var start = Math.Max(0, index - called.GetParameters().Length);
                instructions.RemoveRange(start, index - start + 1);
                index = start - 1;
            }
            else
            {
                if (instructions[index].OpCode == OpCodes.Nop)
                {
                    instructions.RemoveAt(index);
                }

                index--;
            }
        }

        return instructions;
    }

    private static bool IsValueConversion(MethodInstruction instruction) =>
        instruction.IsConversion ||
        (instruction.OpCode == OpCodes.Newobj && instruction.Operand is ConstructorInfo { DeclaringType: { IsGenericType: true } type } &&
            type.GetGenericTypeDefinition() == typeof(Nullable<>));

    private static bool IsLoadOfFirstParameter(MethodInstruction instruction) =>
        instruction.OpCode == OpCodes.Ldarg_1 ||
        (instruction.OpCode.OperandType is OperandType.ShortInlineVar or OperandType.InlineVar &&
            instruction.OpCode.Name!.StartsWith("ldarg.", StringComparison.Ordinal) && instruction.Operand is 1);

    private static MethodBase? GetCalledGetter(MethodInstruction instruction) =>
        instruction is { OpCode.FlowControl: FlowControl.Call, Operand: MethodBase called } && instruction.OpCode != OpCodes.Newobj && IsGetter(called)
            ? called
            : null;

    // A lambda that a value is made from is used other than as a getter, such as to be invoked, stored or passed on.
    private void Use(IEnumerable<StackValue> values)
    {
        foreach (var value in values)
        {
            Use(value.Reads);
            _otherLambdas.UnionWith(value.Lambdas);
        }
    }

    private void Use(IEnumerable<(Type SubjectType, string Member)> reads) => _uncheckedReads.UnionWith(reads);

    private StackValue Combine(StackValue[] values)
    {
        _otherLambdas.UnionWith(values.SelectMany(value => value.Lambdas));
        return StackValue.Combine(values);
    }

    private static StackValue[] Pop(Stack<StackValue> stack, int count)
    {
        var values = new StackValue[count];
        for (var index = count - 1; index >= 0; index--)
        {
            values[index] = stack.Pop();
        }

        return values;
    }

    // Such as Popref_popi, which takes two values.
    private static int CountValues(StackBehaviour behavior) =>
        behavior is StackBehaviour.Pop0 or StackBehaviour.Push0 ? 0 : behavior.ToString().Split('_').Length;

    // The source text of a getter in the form that the read methods accept: [static] parameter => parameter.Property, with
    // the parameter in parentheses or not.
    [GeneratedRegex(@"^\s*(static\s+)?(\(\s*(?<parameter>\w+)\s*\)|(?<parameter>\w+))\s*=>\s*\k<parameter>\.(?<property>\w+)\s*$")]
    private static partial Regex GetterTextPattern();

    /// <summary>
    /// A value on the evaluation stack: the reads it was made from, each with the subject class or interface, whose value has
    /// not been used yet, the lambdas whose delegate it may be, and its text when it is a constant.
    /// </summary>
    private sealed record StackValue(HashSet<(Type SubjectType, string Member)> Reads, HashSet<MethodBase> Lambdas, string? Text)
    {
        public static StackValue Unknown { get; } = new([], [], null);

        public static StackValue Combine(StackValue[] values) => new([.. values.SelectMany(value => value.Reads)], [], null);

        public StackValue Merge(StackValue other) =>
            new([.. Reads, .. other.Reads], [.. Lambdas, .. other.Lambdas], Text == other.Text ? Text : null);

        public bool IsSameAs(StackValue other) => Reads.SetEquals(other.Reads) && Lambdas.SetEquals(other.Lambdas) && Text == other.Text;
    }
}

/// <summary>What a method reads unchecked, and how it uses the lambdas it creates.</summary>
/// <param name="UncheckedReads">The members that the method reads unchecked, each with the subject class or interface.</param>
/// <param name="Getters">
/// The lambdas that the method passes as the getter of a read method of the permissions, each of which reads only the
/// property that the constant source text passed with it names.
/// </param>
/// <param name="OtherLambdas">The lambdas that the method uses otherwise, such as to invoke, store or pass them on.</param>
internal sealed record MethodReads(
    IReadOnlySet<(Type SubjectType, string Member)> UncheckedReads,
    IReadOnlySet<MethodBase> Getters,
    IReadOnlySet<MethodBase> OtherLambdas);
