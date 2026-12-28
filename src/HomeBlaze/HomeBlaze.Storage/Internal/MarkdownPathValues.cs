using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Storage.Internal;

/// <summary>
/// The values that one render of a page or of a fragment has read, by path, so that the render resolves and reads each path
/// once and shows the same value in every place.
/// </summary>
/// <remarks>
/// Pass it only to expressions of one page, from which their paths resolve, and call <see cref="Clear"/> before each render.
/// Not thread safe.
/// </remarks>
public sealed class MarkdownPathValues
{
    // Created by the first value, so that a page without expressions has none.
    private Dictionary<string, ExpressionValue>? _values;

    /// <summary>Forgets all values, so that the next render reads and records them again.</summary>
    public void Clear() => _values?.Clear();

    internal bool TryGet(string path, out ExpressionValue value)
    {
        if (_values is not null)
        {
            return _values.TryGetValue(path, out value);
        }

        value = default;
        return false;
    }

    internal void Add(string path, ExpressionValue value) => (_values ??= new(StringComparer.Ordinal)).Add(path, value);
}
