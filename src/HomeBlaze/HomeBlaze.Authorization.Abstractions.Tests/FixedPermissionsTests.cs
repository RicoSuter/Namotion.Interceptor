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
    public void WhenDenyAllOrUnrestrictedIsAskedForRoleNames_ThenTheyNameNoRoleWithDenyRules()
    {
        // Act
        var denyAllNames = AskEveryQuestion(FixedPermissions.DenyAll, names: true);
        var unrestrictedNames = AskEveryQuestion(FixedPermissions.Unrestricted, names: true);

        // Assert
        Assert.NotEmpty(denyAllNames);
        Assert.All(denyAllNames, answer => Assert.True(answer.Value, answer.Key));
        Assert.All(unrestrictedNames, answer => Assert.True(answer.Value, answer.Key));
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

    [Fact]
    public void WhenDenyAllIsAskedToActThroughRoles_ThenItIsRefusedNamingEachRole()
    {
        // Act
        var result = FixedPermissions.DenyAll.GetActThrough(["x"]);

        // Assert
        Assert.False(result.IsAllowed);
        Assert.Equal(["x"], result.MissingRoles);
    }

    // Calls every method of IUserPermissions with a registered member, its subject, the name of a property or a set of roles; a method that takes
    // anything else, or answers with anything but a decision or an act-through result, fails the test, so that a new
    // question is answered here as well. GetValue gives a value, not a decision, and is asked only for a member CanRead
    // allows. With names, gives for each method answering with an act-through result whether it named no role with deny rules.
    private static Dictionary<string, bool> AskEveryQuestion(IUserPermissions permissions, bool names = false)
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
                var type when type == typeof(IReadOnlyCollection<string>) => new[] { "reader" },
                var type => throw new InvalidOperationException($"{method.Name} takes a {type.Name}, which this test cannot give.")
            }).ToArray();

            var answer = method.Invoke(permissions, arguments);
            if (answer is bool decision && !names)
            {
                answers[method.Name] = decision;
            }
            else if (answer is ActThroughResult result)
            {
                answers[method.Name] = names ? result.MissingRolesWithDenyRules.Count == 0 : result.IsAllowed;
            }
            else if (answer is not bool)
            {
                throw new InvalidOperationException($"{method.Name} answers with a {method.ReturnType.Name}, which this test cannot check.");
            }
        }

        return answers;
    }
}

[InterceptorSubject]
public partial class FixedPermissionsTestSubject
{
    public partial int Value { get; set; }
}
