using System.Collections.Immutable;
using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Registry.Abstractions;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Evaluation;

public class WorkedExampleTests
{
    private static readonly IMemberTagProvider Tags = new DelegateTagProvider(GetTags, ["attribute", "subjects", "state", "operation", "secret"]);

    private static ImmutableArray<string> GetTags(RegisteredSubjectProperty member)
    {
        if (member.IsAttribute)
        {
            return ["attribute"];
        }

        if (member.CanContainSubjects)
        {
            return ["subjects"];
        }

        return member.Name switch
        {
            nameof(Light.IsOn) => ["state", "operation"],
            nameof(Wifi.Password) => ["state", "secret"],
            _ => ["state"]
        };
    }

    private static readonly AuthorizationRole FullReader = Role("FullReader", allow:
    [
        Rule([PermissionAction.Read, History], tags: ["state"]),
        Rule([PermissionAction.Read], tags: ["subjects"]),
        Rule([PermissionAction.Read], tags: ["attribute"])
    ]);

    private static readonly AuthorizationRole LightOperator = Role("LightOperator",
        includes: ["FullReader"],
        allow: [Rule([PermissionAction.Write, Execute], types: [typeof(ILight).FullName!], paths: ["**/IsOn", "**/Brightness"])],
        deny: [Rule([PermissionAction.Write, Execute], paths: ["Rooms[Bedroom]/**"])]);

    private static readonly ImmutableArray<PermissionRule> SystemDeny =
    [
        Rule([PermissionAction.Read, PermissionAction.Write, History], tags: ["secret"]),
        Rule(KnownActions, types: [typeof(Wifi).FullName!])
    ];

    private static AuthorizationPolicy Policy(Home home) => Compile([FullReader, LightOperator], ["LightOperator"], SystemDeny, Tags, root: home);

    [Fact]
    public void WhenKitchenLightIsWritten_ThenItIsAllowed()
    {
        // Arrange
        var home = Create();
        var brightness = Member(home.Rooms["Kitchen"].Lights["Ceiling"], nameof(Light.Brightness));

        // Act
        var canWriteBrightness = Policy(home).CanWrite(brightness);

        // Assert
        Assert.True(canWriteBrightness);
    }

    [Fact]
    public void WhenBedroomLightIsOperated_ThenTheBranchDenyWins()
    {
        // Arrange
        var home = Create();
        var isOn = Member(home.Rooms["Bedroom"].Lights["Lamp"], nameof(Light.IsOn));

        // Act
        var decision = Policy(home).Explain(isOn, Execute);

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.Same(LightOperator, decision.AllowedBy);
        Assert.Same(LightOperator, decision.DeniedBy);
    }

    [Fact]
    public void WhenBedroomLightIsRead_ThenTheBranchDenyDoesNotApplyToRead()
    {
        // Arrange
        var home = Create();
        var policy = Policy(home);
        var brightness = Member(home.Rooms["Bedroom"].Lights["Lamp"], nameof(Light.Brightness));

        // Act
        var canReadBrightness = policy.CanRead(brightness);
        var isAllowedBrightness = policy.IsAllowed(brightness, History);

        // Assert
        Assert.True(canReadBrightness);
        Assert.True(isAllowedBrightness);
    }

    [Fact]
    public void WhenASecretIsRead_ThenTheSystemDeniesIt()
    {
        // Arrange
        var home = Create();
        var policy = Policy(home);

        // Act
        var decision = policy.Explain(Member(home.Wifi!, nameof(Wifi.Password)), PermissionAction.Read);

        // Assert
        Assert.False(decision.IsAllowed);
        Assert.True(decision.IsDeniedBySystem);
        Assert.Null(decision.DeniedBy);
        Assert.Equal(["secret"], decision.DeniedByRule!.Tags.AsEnumerable());
    }

    [Fact]
    public void WhenASubjectTypeIsDeniedBySystem_ThenTheSubjectIsNotReadable()
    {
        // Arrange
        var home = Create();
        var policy = Policy(home);

        // Act
        var canReadSsid = policy.CanRead(Member(home.Wifi!, nameof(Wifi.Ssid)));
        var canReadSubject = policy.IsReadable(Registered(home.Wifi!));

        // Assert
        Assert.False(canReadSsid);
        Assert.False(canReadSubject);
    }

    [Fact]
    public void WhenTheTreeIsBrowsed_ThenEverythingButWifiIsReadable()
    {
        // Arrange
        var home = Create();
        var policy = Policy(home);
        var sensor = home.Rooms["Kitchen"].Sensor!;

        // Act
        var canReadHomeSubject = policy.IsReadable(Registered(home));
        var canReadKitchenSubject = policy.IsReadable(Registered(home.Rooms["Kitchen"]));
        var canReadSensorSubject = policy.IsReadable(Registered(sensor));
        var canReadSensorTemperatureUnit = policy.CanRead(Attribute(sensor, nameof(Sensor.Temperature), "Unit"));
        var canReadBedroomLampSubject = policy.IsReadable(Registered(home.Rooms["Bedroom"].Lights["Lamp"]));
        var canReadWifiSubject = policy.IsReadable(Registered(home.Wifi!));

        // Assert
        Assert.True(canReadHomeSubject);
        Assert.True(canReadKitchenSubject);
        Assert.True(canReadSensorSubject);
        Assert.True(canReadSensorTemperatureUnit);
        Assert.True(canReadBedroomLampSubject);
        Assert.False(canReadWifiSubject);
    }
}
