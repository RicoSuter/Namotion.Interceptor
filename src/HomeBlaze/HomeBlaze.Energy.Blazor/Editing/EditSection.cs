namespace HomeBlaze.Energy.Blazor.Editing;

/// <summary>The sections of the dialog of an energy manager, in the order in which an owner fills them in. The first three are required.</summary>
public enum EditSection
{
    /// <summary>The meters and batteries.</summary>
    House,

    /// <summary>The wallboxes and their order.</summary>
    Wallboxes,

    /// <summary>The prices.</summary>
    Prices,

    /// <summary>The cables that several wallboxes share.</summary>
    Cables,

    /// <summary>How fast the wallboxes react.</summary>
    WaitingTimes,

    /// <summary>What the owner gets messages about.</summary>
    Notifications,

    /// <summary>The title and the simulated time.</summary>
    General
}
