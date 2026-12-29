namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>How the simulated controller answers a request of a function.</summary>
internal enum SimulatedAnswer
{
    /// <summary>With the response the function defines.</summary>
    Answer,

    /// <summary>With no response, so the host's response wait times out.</summary>
    Silent,

    /// <summary>With a one-byte response that no request of the function accepts.</summary>
    Garbage,

    /// <summary>With a NAK on every attempt and no response, so the host's request fails with <see cref="ZWaveControllerException"/>.</summary>
    Refused
}
