using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>
/// Finds the unchecked reads of one method, and how it uses the lambdas it creates. Runs its compiled code over every branch
/// on an evaluation stack that holds, in place of data, where each value comes from, which reads it was made from and which
/// lambdas it is a delegate of, until nothing new arrives anywhere.
/// </summary>
internal sealed class MethodReadScan(MethodBase method, SubjectTypes subjectTypes)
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

        Execute(offset, instruction, stack);

        foreach (var target in instruction.Targets)
        {
            Enter(target, instruction.IsLeave ? [] : stack.Reverse());
        }

        if (instruction.OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw))
        {
            Enter(instruction.Next, stack.Reverse());
        }
    }

    private void Execute(int offset, MethodInstruction instruction, Stack<StackValue> stack)
    {
        var opCode = instruction.OpCode;
        if (opCode.FlowControl == FlowControl.Call && instruction.Operand is MethodBase called)
        {
            Call(offset, called, opCode == OpCodes.Newobj, stack);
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
        else if (opCode == OpCodes.Ldfld || opCode == OpCodes.Ldflda)
        {
            var owner = stack.Pop();
            stack.Push(owner with { Origin = $"{owner.Origin}.{((FieldInfo)instruction.Operand!).Name}", Text = null });
        }
        else if (!instruction.IsConversion && !instruction.IsLeave)
        {
            ExecuteOther(instruction, stack);
        }
    }

    // What is computed from a read still holds it. What an instruction without a result takes, such as to store it or to
    // branch on it, is used.
    private void ExecuteOther(MethodInstruction instruction, Stack<StackValue> stack)
    {
        var values = Pop(stack, CountValues(instruction.OpCode.StackBehaviourPop));
        if (CountValues(instruction.OpCode.StackBehaviourPush) == 0)
        {
            Use(values);
            return;
        }

        stack.Push(instruction.Operand switch
        {
            string text => StackValue.Unknown with { Text = text },
            int variable => StackValue.Unknown with { Origin = $"{(instruction.OpCode.Name!.Contains("arg", StringComparison.Ordinal) ? "argument" : "local")} {variable}" },
            _ => Combine(values)
        });
    }

    private void Call(int offset, MethodBase called, bool isNew, Stack<StackValue> stack)
    {
        var arguments = Pop(stack, called.GetParameters().Length + (called.IsStatic || isNew ? 0 : 1));
        var hasResult = isNew || (called is MethodInfo { ReturnType: var returnType } && returnType != typeof(void));
        var result = GetResult(called, isNew, arguments);

        if (hasResult)
        {
            // A property gives the same subject each time, the result of any other call is only known to be itself.
            stack.Push(result with { Origin = IsGetter(called) ? $"{arguments[0].Origin}.{called.Name}" : $"call {offset}" });
        }
        else
        {
            Use([result]);
        }
    }

    private StackValue GetResult(MethodBase called, bool isNew, StackValue[] arguments)
    {
        if (IsHelper(called))
        {
            UseInHelper(called, arguments);
            return StackValue.Unknown;
        }

        if (IsReadMethod(called))
        {
            UseInReadMethod(arguments);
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
            return StackValue.Unknown with { Reads = [new PendingRead(called.DeclaringType!, member, arguments[0].Origin)] };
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

    // The arguments are the permissions, the subject, the getter, then the fallback, the value given out or the source text
    // of the getter. The getter runs only when the property is checked, and only a lambda that reads one property of its
    // parameter is accepted.
    private void UseInReadMethod(StackValue[] arguments)
    {
        _getters.UnionWith(arguments[2].Lambdas);
        Use(arguments[2].Reads);
        Use(arguments.Where((_, index) => index != 2));
    }

    private static bool IsHelper(MethodBase called) =>
        called.DeclaringType == typeof(PermissionsComponentBase) && called.Name is "Read" or "Shown" or "CountShown";

    // The arguments are the component, the subject, the name of the property and its value. Read does not check whether the
    // viewer is shown a subject that is the value.
    private void UseInHelper(MethodBase called, StackValue[] arguments)
    {
        var isSubjectRead = called.Name == "Read" && subjectTypes.ContainsAny(called.GetGenericArguments()[0]);
        Use(arguments[..3]);
        _otherLambdas.UnionWith(arguments[3].Lambdas);
        Use(arguments[3].Reads.Where(read =>
            isSubjectRead || read.Member != arguments[2].Text || read.SubjectOrigin.Length == 0 || read.SubjectOrigin != arguments[1].Origin));
    }

    // A lambda that a value is made from is used other than as a getter, such as to be invoked, stored or passed on.
    private void Use(IEnumerable<StackValue> values)
    {
        foreach (var value in values)
        {
            Use(value.Reads);
            _otherLambdas.UnionWith(value.Lambdas);
        }
    }

    private void Use(IEnumerable<PendingRead> reads) =>
        _uncheckedReads.UnionWith(reads.Select(read => (SubjectTypes.GetDefinition(read.SubjectType), read.Member)));

    private StackValue Combine(StackValue[] values)
    {
        _otherLambdas.UnionWith(values.SelectMany(value => value.Lambdas));
        return StackValue.Combine(values, string.Empty);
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

    /// <summary>A read whose value has not been used yet, with the origin of the subject.</summary>
    private readonly record struct PendingRead(Type SubjectType, string Member, string SubjectOrigin);

    /// <summary>
    /// A value on the evaluation stack: where it comes from, so that two values are known to be the same subject, or empty
    /// when that is not known; the text when it is a constant; the reads it was made from; and the lambdas whose delegate it
    /// may be.
    /// </summary>
    private sealed record StackValue(string Origin, string? Text, HashSet<PendingRead> Reads, HashSet<MethodBase> Lambdas)
    {
        public static StackValue Unknown { get; } = new(string.Empty, null, [], []);

        public static StackValue Combine(StackValue[] values, string origin) =>
            new(origin, null, [.. values.SelectMany(value => value.Reads)], []);

        public StackValue Merge(StackValue other) => new(
            Origin == other.Origin ? Origin : string.Empty,
            Text == other.Text ? Text : null,
            [.. Reads, .. other.Reads],
            [.. Lambdas, .. other.Lambdas]);

        public bool IsSameAs(StackValue other) =>
            Origin == other.Origin && Text == other.Text && Reads.SetEquals(other.Reads) && Lambdas.SetEquals(other.Lambdas);
    }
}

/// <summary>What a method reads unchecked, and how it uses the lambdas it creates.</summary>
/// <param name="UncheckedReads">The members that the method reads unchecked, each with the subject class or interface.</param>
/// <param name="Getters">The lambdas that the method passes as the getter of a read method of the permissions.</param>
/// <param name="OtherLambdas">The lambdas that the method uses otherwise, such as to invoke, store or pass them on.</param>
internal sealed record MethodReads(
    IReadOnlySet<(Type SubjectType, string Member)> UncheckedReads,
    IReadOnlySet<MethodBase> Getters,
    IReadOnlySet<MethodBase> OtherLambdas);
