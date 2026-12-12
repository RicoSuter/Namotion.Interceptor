using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

namespace HomeBlaze.Host.Tests.Access.Guard;

/// <summary>An instruction of the compiled code of a method.</summary>
/// <param name="OpCode">The operation.</param>
/// <param name="Operand">
/// The member, the text, the number of the argument or local, or the offsets the instruction jumps to; null for anything
/// else.
/// </param>
/// <param name="Next">The offset of the instruction after it.</param>
internal readonly partial record struct MethodInstruction(OpCode OpCode, object? Operand, int Next)
{
    private const byte TwoByteOpCodePrefix = 0xFE;

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    /// <summary>Gets whether the instruction leaves a protected block, which empties the evaluation stack.</summary>
    public bool IsLeave => OpCode == OpCodes.Leave || OpCode == OpCodes.Leave_S;

    /// <summary>Gets whether the instruction jumps depending on whether the value it takes is null, zero or false.</summary>
    public bool IsTest => OpCode == OpCodes.Brtrue || OpCode == OpCodes.Brtrue_S || OpCode == OpCodes.Brfalse || OpCode == OpCodes.Brfalse_S;

    /// <summary>Gets whether the instruction gives the value it takes as another type.</summary>
    public bool IsConversion =>
        OpCode == OpCodes.Castclass || OpCode == OpCodes.Isinst || OpCode == OpCodes.Box || OpCode == OpCodes.Unbox_Any;

    /// <summary>Gets the offsets the instruction may jump to.</summary>
    public int[] Targets => Operand as int[] ?? [];

    /// <summary>Decodes the instructions of the method by their offset; none for a method without code.</summary>
    public static Dictionary<int, MethodInstruction> Decode(MethodBase method)
    {
        var instructions = new Dictionary<int, MethodInstruction>();
        var code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        var offset = 0;
        while (offset < code.Length)
        {
            var value = code[offset] == TwoByteOpCodePrefix ? (short)((TwoByteOpCodePrefix << 8) | code[offset + 1]) : code[offset];
            var opCode = OpCodesByValue[value];
            var operandOffset = offset + opCode.Size;
            var next = operandOffset + GetOperandSize(opCode, code, operandOffset);
            instructions[offset] = new MethodInstruction(opCode, DecodeOperand(method, opCode, code, operandOffset, next), next);
            offset = next;
        }

        return instructions;
    }

    private static int GetOperandSize(OpCode opCode, byte[] code, int offset) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, offset)),
        _ => 4
    };

    private static object? DecodeOperand(MethodBase method, OpCode opCode, byte[] code, int offset, int next) => opCode.OperandType switch
    {
        OperandType.InlineNone => DecodeVariable(opCode),
        OperandType.ShortInlineVar => (int)code[offset],
        OperandType.InlineVar => (int)BitConverter.ToUInt16(code, offset),
        OperandType.ShortInlineBrTarget => new[] { next + (sbyte)code[offset] },
        OperandType.InlineBrTarget => new[] { next + BitConverter.ToInt32(code, offset) },
        OperandType.InlineSwitch => Enumerable.Range(1, BitConverter.ToInt32(code, offset))
            .Select(index => next + BitConverter.ToInt32(code, offset + (4 * index)))
            .ToArray(),
        OperandType.InlineString => method.Module.ResolveString(BitConverter.ToInt32(code, offset)),
        OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok =>
            method.Module.ResolveMember(
                BitConverter.ToInt32(code, offset),
                method.DeclaringType?.GetGenericArguments(),
                method.IsGenericMethod ? method.GetGenericArguments() : null),
        _ => null
    };

    private static object? DecodeVariable(OpCode opCode) =>
        VariablePattern().Match(opCode.Name!) is { Success: true } match
            ? int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)
            : null;

    // An instruction such as ldloc.2 names its variable itself.
    [GeneratedRegex(@"^(ld|st)(arg|loc)\.(?<number>\d)$")]
    private static partial Regex VariablePattern();
}
