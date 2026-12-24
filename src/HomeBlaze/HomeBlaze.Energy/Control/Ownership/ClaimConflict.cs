namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// A device or meter that another manager owns.
/// </summary>
/// <param name="Path">The canonical path of the device or meter.</param>
/// <param name="Owner">Who owns it.</param>
internal sealed record ClaimConflict(string Path, ControlOwner Owner);
