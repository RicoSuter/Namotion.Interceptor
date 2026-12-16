using System.Reflection;
using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Abstractions.Tests;

public class FixedPermissionsTests
{
    [Fact]
    public void WhenEveryQuestionIsAskedOfDenyAll_ThenEachIsDenied()
    {
        // Act
        var answers = AskEveryQuestion(FixedPermissions.DenyAll);

        // Assert
        Assert.NotEmpty(answers);
        Assert.All(answers, answer => Assert.False(answer.Value, answer.Key));
    }

    [Fact]
    public void WhenEveryQuestionIsAskedOfUnrestricted_ThenEachIsAllowed()
    {
        // Act
        var answers = AskEveryQuestion(FixedPermissions.Unrestricted);

        // Assert
        Assert.NotEmpty(answers);
        Assert.All(answers, answer => Assert.True(answer.Value, answer.Key));
    }

    [Fact]
    public void WhenThereCanBeNoSuchMetadata_ThenUnrestrictedPermissionsMayNotWriteIt()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var registered = new FixedPermissionsTestSubject(context).TryGetRegisteredSubject()!;

        // Act
        var canWriteMetadataOfTheMetadata = FixedPermissions.Unrestricted.CanWriteMetadata(registered, KnownAttributes.Metadata);
        var canWriteMetadataOfTheSubject = FixedPermissions.Unrestricted.CanWriteMetadata(registered, null);

        // Assert
        Assert.False(canWriteMetadataOfTheMetadata);
        Assert.True(canWriteMetadataOfTheSubject);
    }

    // Calls every method of IUserPermissions with a registered member, its subject or the name of a property; a method that
    // takes anything else, or answers with anything but a decision, fails the test, so that a new question is answered here
    // as well. GetValue gives a value, not a decision, and is asked only for a member CanRead allows.
    private static Dictionary<string, bool> AskEveryQuestion(IUserPermissions permissions)
    {
        var subject = new FixedPermissionsTestSubject(InterceptorSubjectContext.Create().WithRegistry());
        var registered = subject.TryGetRegisteredSubject()!;
        var member = registered.TryGetProperty(nameof(FixedPermissionsTestSubject.Value))!;

        var answers = new Dictionary<string, bool>();
        foreach (var method in typeof(IUserPermissions).GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(method => !method.IsSpecialName && method.Name != nameof(IUserPermissions.GetValue)))
        {
            var arguments = method.GetParameters().Select(parameter => parameter.ParameterType switch
            {
                var type when type == typeof(RegisteredSubjectProperty) => (object)member,
                var type when type == typeof(RegisteredSubject) => registered,
                var type when type == typeof(string) => member.Name,
                var type => throw new InvalidOperationException($"{method.Name} takes a {type.Name}, which this test cannot give.")
            }).ToArray();

            answers[method.Name] = method.Invoke(permissions, arguments) is bool decision
                ? decision
                : throw new InvalidOperationException($"{method.Name} answers with a {method.ReturnType.Name}, which this test cannot check.");
        }

        return answers;
    }
}

[InterceptorSubject]
public partial class FixedPermissionsTestSubject
{
    public partial int Value { get; set; }
}
