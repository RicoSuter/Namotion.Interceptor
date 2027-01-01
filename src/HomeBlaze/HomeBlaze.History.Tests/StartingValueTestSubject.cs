using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.History.Tests;

[InterceptorSubject]
public partial class StartingValueTestSubject
{
    [State]
    public partial double Temperature { get; set; }

    [State]
    public partial bool IsConnected { get; set; }

    [State]
    public partial bool? IsPluggedIn { get; set; }

    [State(IsHistorized = false)]
    public partial double Noise { get; set; }

    [Derived]
    [State]
    public double? DoubledTemperature => Temperature == 0 ? null : Temperature * 2;

    [Derived]
    [State]
    public double Broken => Temperature > 0 ? throw new InvalidOperationException("broken") : 1;

    [Derived]
    [State]
    public bool IsHot => Temperature > 30;

    [State]
    public int Untracked => 5;

    public partial StartingValueTestSubject? Child { get; set; }

    public partial StartingValueTestSubject[] Items { get; set; }

    public StartingValueTestSubject()
    {
        Items = [];
    }
}
