using System.Globalization;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// The values a device database condition can compare. Null marks an unknown value; a comparison with it is false.
/// </summary>
internal readonly record struct ZWaveDeviceConditionContext(
    ushort ManufacturerId, ushort ProductType, ushort ProductId, ZWaveVersion? FirmwareVersion, ZWaveVersion? SdkVersion);

/// <summary>
/// A parsed condition of the zwave-js device database: comparisons of firmwareVersion, sdkVersion (versions) and
/// manufacturerId, productType, productId (numbers) with ===, !==, &lt;, &lt;=, &gt;, &gt;=, combined with &amp;&amp;
/// (binding tighter) and ||, without parentheses.
/// </summary>
internal abstract class ZWaveDeviceCondition
{
    public abstract bool Evaluate(in ZWaveDeviceConditionContext context);

    /// <exception cref="FormatException">The condition is not valid in the condition language.</exception>
    public static ZWaveDeviceCondition Parse(string condition)
    {
        var parser = new Parser(condition);
        var result = parser.ParseOr();
        parser.ExpectEnd();
        return result;
    }

    private enum Operator
    {
        Equal,
        NotEqual,
        Less,
        LessOrEqual,
        Greater,
        GreaterOrEqual
    }

    private sealed class Or(ZWaveDeviceCondition[] operands) : ZWaveDeviceCondition
    {
        public override bool Evaluate(in ZWaveDeviceConditionContext context)
        {
            foreach (var operand in operands)
            {
                if (operand.Evaluate(context))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class And(ZWaveDeviceCondition[] operands) : ZWaveDeviceCondition
    {
        public override bool Evaluate(in ZWaveDeviceConditionContext context)
        {
            foreach (var operand in operands)
            {
                if (!operand.Evaluate(context))
                {
                    return false;
                }
            }

            return true;
        }
    }

    private sealed class VersionComparison(bool isSdkVersion, Operator comparison, ZWaveVersion value) : ZWaveDeviceCondition
    {
        public override bool Evaluate(in ZWaveDeviceConditionContext context)
            => (isSdkVersion ? context.SdkVersion : context.FirmwareVersion) is { } actual && Compare(actual.CompareTo(value), comparison);
    }

    private sealed class NumberComparison(Func<ZWaveDeviceConditionContext, ushort> select, Operator comparison, ushort value) : ZWaveDeviceCondition
    {
        public override bool Evaluate(in ZWaveDeviceConditionContext context) => Compare(select(context).CompareTo(value), comparison);
    }

    private static bool Compare(int comparison, Operator @operator) => @operator switch
    {
        Operator.Equal => comparison == 0,
        Operator.NotEqual => comparison != 0,
        Operator.Less => comparison < 0,
        Operator.LessOrEqual => comparison <= 0,
        Operator.Greater => comparison > 0,
        _ => comparison >= 0
    };

    private ref struct Parser(string text)
    {
        private readonly string _text = text;
        private int _position;

        public ZWaveDeviceCondition ParseOr()
        {
            var first = ParseAnd();
            if (!TryConsume("||"))
            {
                return first;
            }

            var operands = new List<ZWaveDeviceCondition> { first };
            do
            {
                operands.Add(ParseAnd());
            }
            while (TryConsume("||"));

            return new Or([.. operands]);
        }

        public void ExpectEnd()
        {
            SkipWhitespace();
            if (_position != _text.Length)
            {
                throw Error("an operator or the end");
            }
        }

        private ZWaveDeviceCondition ParseAnd()
        {
            var first = ParseComparison();
            if (!TryConsume("&&"))
            {
                return first;
            }

            var operands = new List<ZWaveDeviceCondition> { first };
            do
            {
                operands.Add(ParseComparison());
            }
            while (TryConsume("&&"));

            return new And([.. operands]);
        }

        private ZWaveDeviceCondition ParseComparison()
        {
            SkipWhitespace();
            var identifierPosition = _position;
            var identifier = ReadWhile(char.IsAsciiLetter);
            Func<ZWaveDeviceConditionContext, ushort>? selectNumber = identifier switch
            {
                "manufacturerId" => context => context.ManufacturerId,
                "productType" => context => context.ProductType,
                "productId" => context => context.ProductId,
                _ => null
            };
            if (selectNumber is null && identifier is not ("firmwareVersion" or "sdkVersion"))
            {
                throw Error("firmwareVersion, sdkVersion, manufacturerId, productType or productId", identifierPosition);
            }

            var comparison = ReadOperator();
            var literal = ReadWhile(character => char.IsAsciiLetterOrDigit(character) || character == '.');
            return selectNumber is null
                ? new VersionComparison(isSdkVersion: identifier == "sdkVersion", comparison, ParseVersion(literal))
                : new NumberComparison(selectNumber, comparison, ParseNumber(literal));
        }

        private Operator ReadOperator()
        {
            foreach (var (token, comparison) in Operators)
            {
                if (TryConsume(token))
                {
                    return comparison;
                }
            }

            throw Error("a comparison operator");
        }

        // A literal without a dot is a number for zwave-js, which never equals a version, so it is rejected.
        private readonly ZWaveVersion ParseVersion(string literal)
            => literal.Contains('.') && ZWaveVersion.TryParse(literal, out var version) ? version : throw Error("a version with major and minor");

        private readonly ushort ParseNumber(string literal)
        {
            var isHexadecimal = literal.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            var digits = isHexadecimal ? literal[2..] : literal;
            var style = isHexadecimal ? NumberStyles.AllowHexSpecifier : NumberStyles.None;
            return digits.Length > 0 && ushort.TryParse(digits, style, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw Error("a number");
        }

        private bool TryConsume(string token)
        {
            SkipWhitespace();
            if (string.CompareOrdinal(_text, _position, token, 0, token.Length) != 0)
            {
                return false;
            }

            _position += token.Length;
            return true;
        }

        private string ReadWhile(Func<char, bool> predicate)
        {
            SkipWhitespace();
            var start = _position;
            while (_position < _text.Length && predicate(_text[_position]))
            {
                _position++;
            }

            return _text[start.._position];
        }

        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
            {
                _position++;
            }
        }

        private readonly FormatException Error(string expected) => Error(expected, _position);

        private readonly FormatException Error(string expected, int position)
            => new($"Invalid device condition '{_text}': expected {expected} at position {position}.");
    }

    // Longest tokens first, so "<=" is not read as "<".
    private static readonly (string Token, Operator Operator)[] Operators =
    [
        ("===", Operator.Equal), ("!==", Operator.NotEqual), ("<=", Operator.LessOrEqual),
        (">=", Operator.GreaterOrEqual), ("<", Operator.Less), (">", Operator.Greater)
    ];
}
