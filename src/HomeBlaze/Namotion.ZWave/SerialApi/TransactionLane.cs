namespace Namotion.ZWave.SerialApi;

/// <summary>
/// The lane of a <see cref="SerialApiTransaction"/> in the <see cref="TransactionQueue"/>: the send loop takes the immediate
/// transactions before the normal ones, and those before the diagnostic ones.
/// </summary>
internal enum TransactionLane : byte
{
    /// <summary>A request in the order it was queued.</summary>
    Normal,

    /// <summary>A request taken before the queued normal and diagnostic ones, such as a reply a device waits for.</summary>
    Immediate,

    /// <summary>
    /// A request taken only when no other one is queued, which waits only
    /// <see cref="SerialApiDriver.DiagnosticResponseTimeout"/> for its response.
    /// </summary>
    Diagnostic
}
