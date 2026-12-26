namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>How the simulated controller answers a request it acknowledged.</summary>
internal enum SimulatedAnswer
{
    /// <summary>With the response the function defines.</summary>
    Answer,

    /// <summary>With no response, so the host's response wait times out.</summary>
    Silent,

    /// <summary>With a one-byte response that no request of the function accepts.</summary>
    Garbage
}
