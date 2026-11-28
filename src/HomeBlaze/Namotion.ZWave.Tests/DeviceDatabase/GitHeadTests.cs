namespace Namotion.ZWave.Tests.DeviceDatabase;

public sealed class GitHeadTests : IDisposable
{
    private const string Commit = "473703662970725e75fcf8d6f2d226c48dc4f3ba";
    private const string OtherCommit = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "zwave-git-head-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void WhenHeadNamesALooseBranch_ThenItsCommitIsRead()
    {
        // Arrange
        Write("clone/.git/HEAD", "ref: refs/heads/master\n");
        Write("clone/.git/refs/heads/master", Commit + "\n");
        Write("clone/.git/packed-refs", $"{OtherCommit} refs/heads/master\n");
        Directory.CreateDirectory(Path.Combine(_root, "clone/packages/config"));

        // Act
        var commit = GitHead.TryReadCommit(Path.Combine(_root, "clone/packages/config"));

        // Assert
        Assert.Equal(Commit, commit);
    }

    [Fact]
    public void WhenTheBranchIsPacked_ThenItsCommitIsReadFromPackedRefs()
    {
        // Arrange
        Write("clone/.git/HEAD", "ref: refs/heads/master\n");
        Write("clone/.git/packed-refs", $"# pack-refs with: peeled fully-peeled sorted\n{OtherCommit} refs/heads/other\n{Commit} refs/heads/master\n^{OtherCommit}\n");

        // Act
        var commit = GitHead.TryReadCommit(Path.Combine(_root, "clone"));

        // Assert
        Assert.Equal(Commit, commit);
    }

    [Fact]
    public void WhenTheCloneIsAWorktree_ThenItsHeadIsReadThroughGitdirAndCommondir()
    {
        // Arrange
        Write("main/.git/refs/heads/feature", Commit + "\n");
        Write("main/.git/worktrees/feature/HEAD", "ref: refs/heads/feature\n");
        Write("main/.git/worktrees/feature/commondir", "../..\n");
        Write("feature/.git", "gitdir: ../main/.git/worktrees/feature\n");

        // Act
        var commit = GitHead.TryReadCommit(Path.Combine(_root, "feature"));

        // Assert
        Assert.Equal(Commit, commit);
    }

    [Fact]
    public void WhenHeadIsDetached_ThenItsCommitIsRead()
    {
        // Arrange
        Write("clone/.git/HEAD", Commit + "\n");

        // Act
        var commit = GitHead.TryReadCommit(Path.Combine(_root, "clone"));

        // Assert
        Assert.Equal(Commit, commit);
    }

    [Theory]
    [InlineData("ref: refs/heads/missing\n")]
    [InlineData("not a commit\n")]
    public void WhenHeadCannotBeResolved_ThenNoCommitIsRead(string head)
    {
        // Arrange
        Write("clone/.git/HEAD", head);

        // Act
        var commit = GitHead.TryReadCommit(Path.Combine(_root, "clone"));

        // Assert
        Assert.Null(commit);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private void Write(string path, string content)
    {
        var fullPath = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }
}
