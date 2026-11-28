using Namotion.ZWave.Generator.Model;
using Namotion.ZWave.Generator.Planning;

namespace Namotion.ZWave.Generator.Writing;

/// <summary>
/// Builds a payload of the latest version with every parameter present, from the model alone.
/// </summary>
internal static class SampleBuilder
{
    private const int PreferredLength = 2;

    public static byte[] Build(CommandPlan command)
    {
        if (command.Scope is null)
        {
            return [0xA0, 0xA1];
        }

        var bytes = new List<byte>();
        Append(command.Scope, bytes);
        return bytes.ToArray();
    }

    private static void Append(ScopePlan scope, List<byte> bytes)
    {
        var sizes = ChooseSizeFieldValues(scope);
        foreach (var parameter in scope.Parameters)
        {
            switch (parameter)
            {
                case IntegerParameter integer when sizes.TryGetValue((integer.Key, 0xFF), out var stored):
                    bytes.Add((byte)stored);
                    break;
                case IntegerParameter integer:
                    var value = scope.FindMember(integer.Key) is null ? (byte)0 : Pattern(integer.Key);
                    bytes.AddRange(Enumerable.Repeat(value, integer.Width));
                    break;
                case StructByteParameter structByte:
                    bytes.Add(GetStructByte(scope, structByte, sizes));
                    break;
                case BytesParameter data:
                    bytes.AddRange(Enumerable.Range(0, GetLength(data.Size, sizes)).Select(index => (byte)(0xA0 + index)));
                    break;
                case GroupParameter group:
                    var count = group.Count is ReferencedSize countField ? sizes[(countField.ParameterKey, countField.Mask)] : PreferredLength;
                    for (var index = 0; index < count; index++)
                    {
                        Append(scope.Groups[group.Key], bytes);
                    }

                    break;
            }
        }
    }

    private static int GetLength(SizeSource size, Dictionary<(int, byte), int> sizes) => size switch
    {
        FixedSize fixedSize => fixedSize.Length,
        RestSize => PreferredLength,
        ReferencedSize referenced => sizes[(referenced.ParameterKey, referenced.Mask)] + referenced.Change,
        _ => throw new InvalidOperationException("Unknown size.")
    };

    private static byte GetStructByte(ScopePlan scope, StructByteParameter structByte, Dictionary<(int, byte), int> sizes)
    {
        var value = 0;
        foreach (var field in structByte.Fields)
        {
            if (scope.FindMember(structByte.Key, field.Mask) is not null)
            {
                // The narrowest mask of the field fits every version, so the sample encodes for each of them.
                value |= field.GetMaskRuns()[0].Mask;
            }
            else if (sizes.TryGetValue((structByte.Key, field.Mask), out var stored))
            {
                value |= (stored << field.Shift) & field.Mask;
            }
        }

        return (byte)value;
    }

    // The value each size field stores; parameters sharing a field share the value.
    private static Dictionary<(int, byte), int> ChooseSizeFieldValues(ScopePlan scope)
    {
        var sizes = new Dictionary<(int, byte), int>();
        foreach (var parameter in scope.Parameters)
        {
            if (LayoutValidator.GetReferencedSize(parameter) is not { } size || sizes.ContainsKey((size.ParameterKey, size.Mask)))
            {
                continue;
            }

            var maximum = size.Mask >> size.Shift;
            var minimum = Math.Max(0, -size.Change);
            var desired = parameter is GroupParameter ? PreferredLength : PreferredLength - size.Change;
            sizes[(size.ParameterKey, size.Mask)] = Math.Min(Math.Max(desired, minimum), maximum);
        }

        return sizes;
    }

    private static byte Pattern(int parameterKey) => (byte)(0x11 * ((parameterKey % 14) + 1));
}
