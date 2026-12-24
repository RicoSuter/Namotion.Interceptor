namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// One run of the control of an energy manager, from its start to its stop, as the owner of devices and meters.
/// </summary>
/// <param name="getTitle">Gets the name of the manager for other managers.</param>
internal sealed class ControlOwner(Func<string> getTitle)
{
    private volatile bool _isControlling;

    /// <summary>
    /// The name of the manager.
    /// </summary>
    public string Title => getTitle();

    /// <summary>
    /// Whether the manager controls its loads. Otherwise it only gives devices back, so others can wait for them.
    /// </summary>
    public bool IsControlling
    {
        get => _isControlling;
        set => _isControlling = value;
    }
}
