using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.AspNetCore.Tests.Models;

[InterceptorSubject]
public partial class Machine
{
    public partial string Name { get; set; }

    public partial Boiler Boiler { get; set; }

    public partial IReadOnlyDictionary<string, Recipe> Recipes { get; set; }

    public partial Dictionary<int, Recipe> Slots { get; set; }

    public partial Recipe[] Queue { get; set; }

    public Machine()
    {
        Name = "Machine";
        Boiler = new Boiler();
        Recipes = new Dictionary<string, Recipe>();
        Slots = [];
        Queue = [];
    }
}
