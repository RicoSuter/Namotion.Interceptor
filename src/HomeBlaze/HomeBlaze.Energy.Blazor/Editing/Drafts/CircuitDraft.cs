using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Editing.Drafts;

/// <summary>A shared cable while it is edited.</summary>
public sealed class CircuitDraft : DraftItem
{
    internal CircuitDraft(string name)
    {
        Name = name;
    }

    internal string Name { get; set; }

    internal CircuitDraft? Parent { get; set; }

    /// <summary>The name of a parent that does not exist, as long as no <see cref="Parent"/> is chosen.</summary>
    internal string? UnknownParent { get; set; }

    /// <summary>In W.</summary>
    internal decimal? MaximumPower { get; set; }

    /// <summary>In A.</summary>
    internal decimal? MaximumCurrent { get; set; }

    internal bool IsEnforcedByDevices { get; set; }

    internal static CircuitDraft From(string name, CircuitConfiguration circuit) => new(name)
    {
        UnknownParent = circuit.Parent,
        MaximumPower = circuit.MaximumPower,
        MaximumCurrent = circuit.MaximumCurrent,
        IsEnforcedByDevices = circuit.IsEnforcedByDevices
    };

    internal CircuitConfiguration ToConfiguration() => new()
    {
        Parent = Parent?.Name ?? UnknownParent,
        MaximumPower = MaximumPower,
        MaximumCurrent = MaximumCurrent,
        IsEnforcedByDevices = IsEnforcedByDevices
    };
}
