using System.ComponentModel.DataAnnotations;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.AspNetCore.Tests.Models;

[InterceptorSubject]
public partial class Boiler
{
    [Range(85.0, 96.0)]
    public partial double TargetTemperature { get; set; }

    public Boiler()
    {
        TargetTemperature = 90.0;
    }
}
