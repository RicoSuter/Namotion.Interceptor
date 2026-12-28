using System.Text.RegularExpressions;
using HomeBlaze.AI.Agents;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentStorageTests
{
    [Theory]
    [InlineData("/Agents/Claude", "Agents_Claude")]
    [InlineData("/Agents/EnergyAdvisor.json", "Agents_EnergyAdvisor.json")]
    [InlineData("/ClaudeCliAgent", "ClaudeCliAgent")]
    [InlineData("/", "_root")]
    public void WhenAPathHasNoUnderscoreOrInvalidCharacter_ThenTheNameIsItsSegmentsJoinedWithUnderscores(string path, string expected)
    {
        // Act
        var name = AgentStorage.GetName(path);

        // Assert
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData("/Agents/A_B", "Agents_A_B")]
    [InlineData("/Agents/A:B", "Agents_A_B")]
    public void WhenAPathHasAnUnderscoreOrInvalidCharacter_ThenTheNameEndsWithAHashOfThePath(string path, string readablePart)
    {
        // Act
        var name = AgentStorage.GetName(path);

        // Assert
        Assert.Matches("^" + Regex.Escape(readablePart) + "__[0-9a-f]{8}$", name);
        Assert.Equal(name, AgentStorage.GetName(path));
    }

    [Theory]
    [InlineData("/Agents/A_B", "/Agents_A/B")]
    [InlineData("/Agents/A_B", "/Agents/A/B")]
    [InlineData("/Agents/A:B", "/Agents/A_B")]
    [InlineData("/A_/B", "/A/_B")]
    [InlineData("/", "/root")]
    public void WhenTwoPathsDiffer_ThenTheirNamesDiffer(string firstPath, string secondPath)
    {
        // Act
        var firstName = AgentStorage.GetName(firstPath);
        var secondName = AgentStorage.GetName(secondPath);

        // Assert
        Assert.NotEqual(firstName, secondName);
    }

    [Theory]
    [InlineData("chat-history", ".session.chat-history.json")]
    [InlineData("claude-cli", ".session.claude-cli.json")]
    public void WhenGettingTheSessionSuffixOfAKind_ThenTheKindIsInTheFileName(string kind, string expected)
    {
        // Act
        var suffix = AgentStorage.GetSessionSuffix(kind);

        // Assert
        Assert.Equal(expected, suffix);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Chat")]
    [InlineData("chat.history")]
    [InlineData("chat/history")]
    public void WhenTheSessionKindIsInvalid_ThenGettingItsSuffixThrows(string kind)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => AgentStorage.GetSessionSuffix(kind));
    }

    [Fact]
    public void WhenDeletingOtherSessionFiles_ThenOnlyTheKeptKindRemainsAndDeletedKindsAreReported()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "Agent.session.chat-history.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "Agent.session.claude-cli.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "Agent.session.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "Other.session.claude-cli.json"), "{}");

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, "Agent", keptKind: "chat-history");

            // Assert
            Assert.True(deletedOtherKind);
            Assert.True(File.Exists(Path.Combine(directory, "Agent.session.chat-history.json")));
            Assert.False(File.Exists(Path.Combine(directory, "Agent.session.claude-cli.json")));
            Assert.False(File.Exists(Path.Combine(directory, "Agent.session.json")));
            Assert.True(File.Exists(Path.Combine(directory, "Other.session.claude-cli.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WhenOnlyALegacySessionFileExists_ThenItIsDeletedWithoutReportingAnotherKind()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "Agent.session.json"), "{}");

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, "Agent", keptKind: "chat-history");

            // Assert
            Assert.False(deletedOtherKind);
            Assert.False(File.Exists(Path.Combine(directory, "Agent.session.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WhenTheKeptKindIsNull_ThenEverySessionFileOfTheAgentIsDeleted()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "Agent.session.chat-history.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "Agent.session.json"), "{}");

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, "Agent", keptKind: null);

            // Assert
            Assert.True(deletedOtherKind);
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WhenTheSessionFilesCannotBeListed_ThenNothingIsThrownAndNoDeletionIsReported()
    {
        // Arrange: a name with a separator makes the listing search a subdirectory that does not exist.
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, Path.Combine("Missing", "Agent"), keptKind: null);

            // Assert
            Assert.False(deletedOtherKind);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
