using HomeBlaze.AI.Agents;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentStorageTests
{
    [Theory]
    [InlineData("chat-history", "session.chat-history.json")]
    [InlineData("claude-cli", "session.claude-cli.json")]
    public void WhenGettingTheSessionFileNameOfAKind_ThenTheKindIsInTheFileName(string kind, string expected)
    {
        // Act
        var fileName = AgentStorage.GetSessionFileName(kind);

        // Assert
        Assert.Equal(expected, fileName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Chat")]
    [InlineData("chat.history")]
    [InlineData("chat/history")]
    public void WhenTheSessionKindIsInvalid_ThenGettingItsFileNameThrows(string kind)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => AgentStorage.GetSessionFileName(kind));
    }

    [Fact]
    public void WhenDeletingOtherSessionFiles_ThenOnlyTheKeptKindRemainsAndDeletedKindsAreReported()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "session.chat-history.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "session.claude-cli.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "memory.json"), "{}");

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, keptKind: "chat-history");

            // Assert
            Assert.True(deletedOtherKind);
            Assert.True(File.Exists(Path.Combine(directory, "session.chat-history.json")));
            Assert.False(File.Exists(Path.Combine(directory, "session.claude-cli.json")));
            Assert.True(File.Exists(Path.Combine(directory, "memory.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void WhenTheKeptKindIsNull_ThenEverySessionFileIsDeleted()
    {
        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "session.chat-history.json"), "{}");
            File.WriteAllText(Path.Combine(directory, "session.claude-cli.json"), "{}");

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, keptKind: null);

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
        if (OperatingSystem.IsWindows())
        {
            // The listing is made to fail through Unix permissions.
            return;
        }

        // Arrange
        var directory = Directory.CreateTempSubdirectory("agent-sessions").FullName;
        try
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            // Act
            var deletedOtherKind = AgentStorage.DeleteOtherSessionFiles(directory, keptKind: null);

            // Assert
            Assert.False(deletedOtherKind);
        }
        finally
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Directory.Delete(directory, recursive: true);
        }
    }
}
