using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Abstractions.Tests;

public class UserPermissionsReadExtensionsTests
{
    private readonly ReadTestSubject _subject;
    private readonly ReadTestSubject _shownChild;
    private readonly ReadTestSubject _hiddenChild;
    private readonly HidingPermissions _permissions = new();

    public UserPermissionsReadExtensionsTests()
    {
        _subject = new ReadTestSubject(InterceptorSubjectContext.Create().WithRegistry()) { Name = "subject", Level = 3 };
        _shownChild = new ReadTestSubject { Name = "shown" };
        _hiddenChild = new ReadTestSubject { Name = "hidden" };
        _subject.Children = [_shownChild, _hiddenChild];
        _subject.ChildrenByName = new Dictionary<string, ReadTestSubject> { ["shown"] = _shownChild, ["hidden"] = _hiddenChild };
        _permissions.HiddenSubjects.Add(_hiddenChild);
    }

    [Fact]
    public void WhenThePropertyIsShown_ThenReadGetsItsValue()
    {
        // Act
        var name = _permissions.Read(_subject, static subject => subject.Name, "fallback");

        // Assert
        Assert.Equal("subject", name);
    }

    [Fact]
    public void WhenThePropertyIsShown_ThenReadRunsItsGetterOnce()
    {
        // Arrange
        var runsBefore = _subject.CountedNameRuns;

        // Act
        var name = _permissions.Read(_subject, static subject => subject.CountedName, "fallback");

        // Assert
        Assert.Equal("subject", name);
        Assert.Equal(runsBefore + 1, _subject.CountedNameRuns);
    }

    [Fact]
    public void WhenThePropertyIsHidden_ThenReadGetsTheFallbackWithoutRunningTheGetter()
    {
        // Arrange
        _permissions.HiddenProperties.Add(nameof(ReadTestSubject.CountedName));
        var runsBefore = _subject.CountedNameRuns;

        // Act
        var name = _permissions.Read(_subject, static subject => subject.CountedName, "fallback");

        // Assert
        Assert.Equal("fallback", name);
        Assert.Equal(runsBefore, _subject.CountedNameRuns);
    }

    [Fact]
    public void WhenThereIsNoSubject_ThenTryReadIsFalse()
    {
        // Act
        var isRead = _permissions.TryRead((ReadTestSubject?)null, static subject => subject.Level, out var level);

        // Assert
        Assert.False(isRead);
        Assert.Null(level);
    }

    [Fact]
    public void WhenAShownPropertyIsNull_ThenTryReadIsTrueWithNull()
    {
        // Arrange
        _subject.Level = null;

        // Act
        var isRead = _permissions.TryRead(_subject, static subject => subject.Level, out var level);

        // Assert
        Assert.True(isRead);
        Assert.Null(level);
    }

    [Fact]
    public void WhenAPropertyThatCannotBeNullIsHidden_ThenTryReadIsFalse()
    {
        // Arrange
        _permissions.HiddenProperties.Add(nameof(ReadTestSubject.IsOn));
        _subject.IsOn = true;

        // Act
        var isRead = _permissions.TryRead(_subject, static subject => subject.IsOn, out var isOn);

        // Assert
        Assert.False(isRead);
        Assert.False(isOn);
    }

    [Fact]
    public void WhenTheSubjectIsReadThroughAnInterface_ThenItsPropertyIsChecked()
    {
        // Arrange
        _permissions.HiddenProperties.Add(nameof(ReadTestSubject.Level));

        // Act
        var isRead = _permissions.TryRead(_subject as IReadTestLevel, static subject => subject.Level, out _);

        // Assert
        Assert.False(isRead);
    }

    [Fact]
    public void WhenTheValueIsAHiddenSubject_ThenTryReadIsFalse()
    {
        // Arrange
        _subject.Child = _hiddenChild;

        // Act
        var isRead = _permissions.TryRead(_subject, static subject => subject.Child, out var child);

        // Assert
        Assert.False(isRead);
        Assert.Null(child);
    }

    [Fact]
    public void WhenTheValueIsAShownSubject_ThenTryReadGetsIt()
    {
        // Arrange
        _subject.Child = _shownChild;

        // Act
        var isRead = _permissions.TryRead(_subject, static subject => subject.Child, out var child);

        // Assert
        Assert.True(isRead);
        Assert.Same(_shownChild, child);
    }

    [Fact]
    public void WhenAValueCollectionIsRead_ThenItIsGotAsItIs()
    {
        // Arrange
        _subject.Names = ["first", "second"];

        // Act
        var names = _permissions.Read(_subject, static subject => subject.Names, []);

        // Assert
        Assert.Equal(["first", "second"], names);
    }

    [Fact]
    public void WhenACollectionOfSubjectsIsRead_ThenReadThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => _permissions.Read(_subject, static subject => subject.Children, []));
        Assert.Throws<ArgumentException>(() => _permissions.Read(_subject, static subject => subject.ChildrenByName, null));
    }

    [Fact]
    public void WhenAnArrayOfSubjectsIsRead_ThenReadSubjectsLeavesOutTheHiddenOnes()
    {
        // Act
        var children = _permissions.ReadSubjects(_subject, static subject => subject.Children);

        // Assert
        Assert.Equal([_shownChild], children);
    }

    [Fact]
    public void WhenADictionaryOfSubjectsIsRead_ThenReadSubjectsGetsTheShownValues()
    {
        // Act
        var children = _permissions.ReadSubjects(_subject, static subject => subject.ChildrenByName);

        // Assert
        Assert.Equal([_shownChild], children);
    }

    [Fact]
    public void WhenACollectionTypedAsASubjectInterfaceIsRead_ThenReadSubjectsLeavesOutTheHiddenOnes()
    {
        // Arrange
        _subject.Levels = [_shownChild, _hiddenChild];

        // Act
        var levels = _permissions.ReadSubjects(_subject, static subject => subject.Levels);

        // Assert
        Assert.Equal([_shownChild], levels);
    }

    [Fact]
    public void WhenADictionaryTypedAsASubjectInterfaceIsRead_ThenTryReadSubjectsGetsTheShownValues()
    {
        // Arrange
        _subject.LevelsByName = new Dictionary<string, IReadTestLevel> { ["shown"] = _shownChild, ["hidden"] = _hiddenChild };

        // Act
        var isRead = _permissions.TryReadSubjects(_subject, static subject => subject.LevelsByName, out var levels);

        // Assert
        Assert.True(isRead);
        Assert.Equal([_shownChild], levels);
    }

    [Fact]
    public void WhenAnItemIsNotASubject_ThenReadSubjectsLeavesItOut()
    {
        // Arrange
        _subject.Levels = [_shownChild, new PlainLevel()];
        _subject.LevelsByName = new Dictionary<string, IReadTestLevel> { ["shown"] = _shownChild, ["plain"] = new PlainLevel() };

        // Act
        var levels = _permissions.ReadSubjects(_subject, static subject => subject.Levels);
        var levelsByName = _permissions.ReadSubjects(_subject, static subject => subject.LevelsByName);

        // Assert
        Assert.Equal([_shownChild], levels);
        Assert.Equal([_shownChild], levelsByName);
    }

    [Fact]
    public void WhenTheCollectionPropertyIsHidden_ThenTryReadSubjectsIsFalseAndReadSubjectsIsEmpty()
    {
        // Arrange
        _permissions.HiddenProperties.Add(nameof(ReadTestSubject.Children));

        // Act
        var isRead = _permissions.TryReadSubjects(_subject, static subject => subject.Children, out var children);
        var readChildren = _permissions.ReadSubjects(_subject, static subject => subject.Children);

        // Assert
        Assert.False(isRead);
        Assert.Empty(children);
        Assert.Empty(readChildren);
    }

    [Fact]
    public void WhenEveryChildIsHidden_ThenTryReadSubjectsIsTrueAndEmpty()
    {
        // Arrange
        _subject.Children = [_hiddenChild];

        // Act
        var isRead = _permissions.TryReadSubjects(_subject, static subject => subject.Children, out var children);

        // Assert
        Assert.True(isRead);
        Assert.Empty(children);
    }

    [Theory]
    [InlineData("subject => subject.Name", "Name")]
    [InlineData("static subject => subject.Name", "Name")]
    [InlineData("(subject) => subject.Name", "Name")]
    [InlineData("static ( s )\n    =>  s.Level ", "Level")]
    [InlineData("_s => _s.Is_On2", "Is_On2")]
    public void WhenTheGetterReadsOneProperty_ThenItsNameIsFound(string getterText, string expected)
    {
        // Act
        var isParsed = GetterText.TryParsePropertyName(getterText, out var propertyName);

        // Assert
        Assert.True(isParsed);
        Assert.Equal(expected, propertyName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("subject.Name")]
    [InlineData("subject => subject.Child.Name")]
    [InlineData("subject => subject.Describe()")]
    [InlineData("subject => other.Name")]
    [InlineData("subject => subjectName.Name")]
    [InlineData("subject => subject")]
    [InlineData("subject => subject.")]
    [InlineData("(ReadTestSubject subject) => subject.Name")]
    [InlineData("subject => subject.Name ?? \"x\"")]
    [InlineData("staticsubject => subject.Name")]
    public void WhenTheGetterIsNotOnePropertyOfItsParameter_ThenItIsRejected(string getterText)
    {
        // Act
        var isParsed = GetterText.TryParsePropertyName(getterText, out var propertyName);

        // Assert
        Assert.False(isParsed);
        Assert.Null(propertyName);
    }

    [Fact]
    public void WhenAGetterReadsAChain_ThenReadThrowsEveryTime()
    {
        // Arrange
        _subject.Child = _shownChild;

        // Act & Assert
        Assert.Throws<ArgumentException>(() => _permissions.Read(_subject, static subject => subject.Child!.Name, null));
        Assert.Throws<ArgumentException>(() => _permissions.Read(_subject, static subject => subject.Child!.Name, null));
    }

    private sealed class PlainLevel : IReadTestLevel
    {
        public int? Level => 1;
    }

    private sealed class HidingPermissions : IUserPermissions
    {
        public HashSet<string> HiddenProperties { get; } = [];

        public HashSet<IInterceptorSubject> HiddenSubjects { get; } = [];

        public event Action? Changed
        {
            add
            {
                // The answers of a test never change.
            }

            remove
            {
                // Nothing was subscribed.
            }
        }

        public bool CanRead(RegisteredSubjectProperty member) => !HiddenProperties.Contains(member.Name);

        public bool CanShow(RegisteredSubject subject) => !HiddenSubjects.Contains(subject.Subject);

        public bool CanWrite(RegisteredSubjectProperty member) => false;

        public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => false;

        public bool CanInvoke(RegisteredSubjectProperty member) => false;

        public bool CanAdminister(RegisteredSubjectProperty member) => false;

        public bool CanReadHistory(RegisteredSubjectProperty member) => false;

        public bool HoldsAllRoles(IReadOnlyCollection<string> roles) => false;

        public bool CanActThrough(IReadOnlyCollection<string> roles) => false;

        public IReadOnlyList<string> GetRolesWithDenyRulesMissingFrom(IReadOnlyCollection<string> roles) => [];
    }
}

public interface IReadTestLevel
{
    int? Level { get; }
}

[InterceptorSubject]
public partial class ReadTestSubject : IReadTestLevel
{
    public partial string? Name { get; set; }

    public partial int? Level { get; set; }

    public partial bool IsOn { get; set; }

    public partial ReadTestSubject? Child { get; set; }

    public partial ReadTestSubject[] Children { get; set; }

    public partial Dictionary<string, ReadTestSubject>? ChildrenByName { get; set; }

    public partial string[] Names { get; set; }

    public partial IReadTestLevel[] Levels { get; set; }

    public partial Dictionary<string, IReadTestLevel>? LevelsByName { get; set; }

    public int CountedNameRuns { get; private set; }

    [Derived]
    public string? CountedName
    {
        get
        {
            CountedNameRuns++;
            return Name;
        }
    }

    public ReadTestSubject()
    {
        Children = [];
        Names = [];
        Levels = [];
    }

    public string Describe() => $"{Name}: {Level}";
}
