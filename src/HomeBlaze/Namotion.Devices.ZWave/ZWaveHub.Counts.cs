using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave;

public partial class ZWaveHub
{
    /// <summary>Gets the number of devices that are alive (listening nodes).</summary>
    [Derived]
    [State(Position = 420)]
    [Category("Devices")]
    public int AliveDeviceCount => CountDevices(static device => device.Status == ZWaveNodeStatus.Alive);

    /// <summary>Gets the number of sleeping devices that are awake.</summary>
    [Derived]
    [State(Position = 421)]
    [Category("Devices")]
    public int AwakeDeviceCount => CountDevices(static device => device.Status == ZWaveNodeStatus.Awake);

    /// <summary>Gets the number of sleeping devices that are asleep.</summary>
    [Derived]
    [State(Position = 422)]
    [Category("Devices")]
    public int AsleepDeviceCount => CountDevices(static device => device.Status == ZWaveNodeStatus.Asleep);

    /// <summary>Gets the number of devices presumed dead.</summary>
    [Derived]
    [State(Position = 423)]
    [Category("Devices")]
    public int DeadDeviceCount => CountDevices(static device => device.Status == ZWaveNodeStatus.Dead);

    /// <summary>Gets the number of devices whose status is not known yet.</summary>
    [Derived]
    [State(Position = 424)]
    [Category("Devices")]
    public int UnknownStatusDeviceCount => CountDevices(static device => device.Status is null or ZWaveNodeStatus.Unknown);

    /// <summary>Gets the number of devices whose interview is complete.</summary>
    [Derived]
    [State(Position = 430)]
    [Category("Interview")]
    public int CompleteInterviewCount => CountDevices(static device => device.InterviewOutcome == ZWaveInterviewOutcome.Complete);

    /// <summary>Gets the number of devices whose interview has not completed yet: not started, in progress or waiting for the node.</summary>
    [Derived]
    [State(Position = 431)]
    [Category("Interview")]
    public int InterviewInProgressCount => CountDevices(static device => device.InterviewOutcome is null or ZWaveInterviewOutcome.NotStarted or ZWaveInterviewOutcome.InProgress or ZWaveInterviewOutcome.WaitingForNode);

    /// <summary>Gets the number of devices whose interview was given up until the next connection.</summary>
    [Derived]
    [State(Position = 432)]
    [Category("Interview")]
    public int GivenUpInterviewCount => CountDevices(static device => device.InterviewOutcome == ZWaveInterviewOutcome.GivenUp);

    /// <summary>Gets the number of devices whose lifeline misses the controller, so that they send no unsolicited reports.</summary>
    [Derived]
    [State(Position = 433)]
    [Category("Interview")]
    public int LifelineMissingDeviceCount => CountDevices(static device => device.IsLifelineMissing == true);

    private int CountDevices(Func<ZWaveDevice, bool> predicate)
    {
        var count = 0;
        foreach (var device in Devices.Values)
        {
            if (predicate(device))
            {
                count++;
            }
        }

        return count;
    }
}
