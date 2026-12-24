namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// The steps of a timeline for which the history has no value, per recorded property. What the rest of the calculation makes up for does not
/// count, such as the power of an idle battery or of a charger without a car.
/// </summary>
/// <param name="first">The first step of the timeline in the added values.</param>
/// <param name="end">The step after the timeline in the added values.</param>
internal sealed class MissingValues(int first, int end)
{
    private readonly Dictionary<string, List<int>> _steps = new(StringComparer.Ordinal);

    /// <summary>
    /// Adds the steps of a property that are <see cref="double.NaN"/>.
    /// </summary>
    public void Add(string path, double[] values)
    {
        for (var index = first; index < end; index++)
        {
            if (double.IsNaN(values[index]))
            {
                AddStep(path, index);
            }
        }
    }

    /// <summary>
    /// Adds the steps of a property before its first known value.
    /// </summary>
    /// <param name="path">The path of the property.</param>
    /// <param name="unknownCount">The number of steps before the first known value.</param>
    public void AddUntil(string path, int unknownCount)
    {
        for (var index = first; index < Math.Min(end, unknownCount); index++)
        {
            AddStep(path, index);
        }
    }

    /// <summary>
    /// Counts the missing steps per path, without the paths that miss none.
    /// </summary>
    /// <param name="start">The first step that counts, from 0 for the first one of the timeline.</param>
    public IEnumerable<(string Path, int Count)> Count(int start) =>
        _steps.Select(entry => (entry.Key, entry.Value.Count(index => index >= first + start))).Where(entry => entry.Item2 > 0);

    private void AddStep(string path, int index)
    {
        if (!_steps.TryGetValue(path, out var steps))
        {
            _steps[path] = steps = [];
        }

        steps.Add(index);
    }
}
