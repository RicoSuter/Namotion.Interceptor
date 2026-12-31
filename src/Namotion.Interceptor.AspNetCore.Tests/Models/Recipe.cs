using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.AspNetCore.Tests.Models;

[InterceptorSubject]
public partial class Recipe
{
    public partial int WaterAmount { get; set; }
}
