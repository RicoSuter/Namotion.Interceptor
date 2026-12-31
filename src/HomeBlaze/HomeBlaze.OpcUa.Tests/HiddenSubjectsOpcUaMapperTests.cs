using HomeBlaze.Authorization;
using HomeBlaze.OpcUa.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.OpcUa.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class HiddenSubjectsOpcUaMapperTests
{
    private readonly HiddenSubjectsOpcUaMapper _mapper = HiddenSubjectsOpcUaMapper.CreateServerMapper();

    [Fact]
    public void WhenPropertyIsState_ThenServerMapperMapsIt()
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isMapped = _mapper.TryGetMapping(GetProperty(root, nameof(ExposureTestRoot.Temperature)), root, out var mapping);

        // Assert
        Assert.True(isMapped);
        Assert.Equal(nameof(ExposureTestRoot.Temperature), mapping!.BrowseName);
    }

    [Fact]
    public void WhenMemberOfOrdinarySubjectHasOpcUaAttribute_ThenServerMapperMapsIt()
    {
        // Arrange
        var root = CreateRoot();
        var property = GetProperty(root.Children["plain"], nameof(MemberTestSubject.Secret));

        // Act
        var isMapped = _mapper.TryGetMapping(property, root, out var mapping);

        // Assert
        Assert.True(isMapped);
        Assert.Equal("Secret", mapping!.BrowseName);
    }

    [Theory]
    [InlineData(nameof(HiddenTestSubject.Name))]
    [InlineData(nameof(HiddenTestSubject.Secret))]
    [InlineData(nameof(HiddenTestSubject.Children))]
    public void WhenPropertyBelongsToHiddenSubject_ThenServerMapperDoesNotMapIt(string propertyName)
    {
        // Arrange
        var root = CreateRoot();
        var property = GetProperty(root.Children["hidden"], propertyName);

        // Act
        var isMapped = _mapper.TryGetMapping(property, root, out var mapping);

        // Assert
        Assert.False(isMapped);
        Assert.Null(mapping);
    }

    [Fact]
    public void WhenAttributedMemberOfHiddenSubject_ThenOnlyTheWrapperKeepsItUnmapped()
    {
        // Arrange
        var root = CreateRoot();
        var property = GetProperty(root.Children["hidden"], nameof(HiddenTestSubject.Secret));

        // Act
        var isMappedByAttributes = new OpcUaAttributeMapper().TryGetMapping(property, root, out _);
        var isMappedByServer = _mapper.TryGetMapping(property, root, out _);

        // Assert
        Assert.True(isMappedByAttributes);
        Assert.False(isMappedByServer);
    }

    [Fact]
    public void WhenHolderTypeIsHiddenAndHasOpcUaNodeAttribute_ThenServerMapperDoesNotMapIt()
    {
        // Arrange
        var root = CreateRoot();
        var property = GetProperty(root, nameof(ExposureTestRoot.AttributedHidden));

        // Act
        var isMappedByAttributes = new OpcUaAttributeMapper().TryGetMapping(property, root, out _);
        var isMappedByServer = _mapper.TryGetMapping(property, root, out _);

        // Assert
        Assert.True(isMappedByAttributes);
        Assert.False(isMappedByServer);
    }

    [Fact]
    public void WhenPropertyBelongsToUser_ThenServerMapperDoesNotMapIt()
    {
        // Arrange
        var root = CreateRoot();
        var user = new User();
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["user"] = user };
        var registeredUser = user.TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.NotEmpty(registeredUser.Properties);
        Assert.All(registeredUser.Properties, property => Assert.False(_mapper.TryGetMapping(property, root, out _)));
    }

    private static ExposureTestRoot CreateRoot()
    {
        var root = new ExposureTestRoot(TestContext.Create())
        {
            Temperature = 21.5,
            AttributedHidden = new AttributedHiddenTestSubject { Name = "Hidden" }
        };

        root.Children = new Dictionary<string, IInterceptorSubject>
        {
            ["hidden"] = new HiddenTestSubject { Name = "Hidden", Secret = "secret" },
            ["plain"] = new MemberTestSubject { Name = "Plain", Secret = "secret" }
        };

        return root;
    }

    private static RegisteredSubjectProperty GetProperty(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;
}
