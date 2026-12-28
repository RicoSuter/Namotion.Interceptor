using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using Xunit;
using Namotion.NuGet.Plugins.Configuration;
using Namotion.NuGet.Plugins.Resolution;
using Namotion.NuGet.Plugins.Tests.Loading;

namespace Namotion.NuGet.Plugins.Tests.Resolution;

/// <summary>
/// Resolves dependency graphs of packages in folder feeds. The expected results follow what <c>dotnet restore</c> resolves
/// for a project that references the root package, except where the library deliberately differs.
/// </summary>
public sealed class DependencyGraphResolverTests : IDisposable
{
    private const string RootName = "Root";

    private readonly string _firstFeed = CreateDirectory();
    private readonly string _secondFeed = CreateDirectory();

    [Fact]
    public async Task WhenARangeIsOpenEnded_ThenTheLowestVersionInTheRangeResolvesAndNotANewerMajor()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.1.0, )"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "1.2.0", "1.3.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.2.0"), versions["Library"]);
    }

    [Theory]
    [InlineData(null, false, "1.0.0")]
    [InlineData(null, true, "2.0.0-beta")]
    [InlineData("0.9.0", false, "0.9.0")]
    [InlineData("3.0.0", false, "3.0.0")]
    public async Task WhenThePluginPackageHasNoVersion_ThenTheLatestVersionOfTheFirstFeedWithOneResolvesAndOtherwiseTheGivenVersion(
        string? requestedVersion, bool includePrerelease, string expectedVersion)
    {
        // Arrange
        WriteVersions(_firstFeed, RootName, "0.9.0", "1.0.0", "2.0.0-beta");
        WriteVersions(_secondFeed, RootName, "3.0.0");
        using var resolver = CreateResolver([_firstFeed, _secondFeed], includePrerelease);

        // Act
        var versions = await ResolveAsync(resolver, requestedVersion);

        // Assert
        Assert.Equal(NuGetVersion.Parse(expectedVersion), versions[RootName]);
    }

    [Fact]
    public async Task WhenThePluginPackageHasNoVersionAndItsLatestVersionIsUnlisted_ThenTheLatestListedVersionResolves()
    {
        // Arrange
        WriteVersions(_firstFeed, RootName, "1.0.0", "2.0.0");
        using var feed = new FakeHttpFeed(_firstFeed);
        feed.UnlistedPackages.Add(new PackageIdentity(RootName, NuGetVersion.Parse("2.0.0")));
        using var resolver = CreateResolver([feed.IndexUrl]);

        // Act
        var versions = await ResolveAsync(resolver, version: null);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.0.0"), versions[RootName]);
    }

    [Fact]
    public async Task WhenThePluginPackageHasNoVersionAndItsLatestVersionTargetsAnIncompatibleFramework_ThenTheLatestCompatibleVersionResolves()
    {
        // Arrange
        WriteWithAssembly(_firstFeed, RootName, "1.0.0", TestPackageWriter.CurrentFramework);
        WriteWithAssembly(_firstFeed, RootName, "2.0.0", TestPackageWriter.NextFramework);
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var versions = await ResolveAsync(resolver, version: null);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.0.0"), versions[RootName]);
    }

    [Theory]
    [InlineData("[1.0.0, )", false, "1.1.0")]
    [InlineData("[1.0.0, )", true, "1.1.0")]
    [InlineData("[1.0.0-beta, )", false, "1.0.0-beta")]
    public async Task WhenResolvingADependency_ThenAPrereleaseResolvesOnlyWhenTheRangeHasAPrereleaseBoundAlsoWhenPrereleasesAreIncluded(
        string range, bool includePrerelease, string expectedVersion)
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", range));
        WriteVersions(_firstFeed, "Library", "1.0.0-beta", "1.0.1-beta", "1.1.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed], includePrerelease);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse(expectedVersion), versions["Library"]);
    }

    [Fact]
    public async Task WhenAnAncestorRequiresAHigherMinimumThanADescendant_ThenTheNearestRangeWinsAlsoOverTheUpperBoundOfTheFartherRange()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[2.0.0, )"), ("Middle", "1.0.0"));
        Write(_firstFeed, "Middle", "1.0.0", ("Library", "[1.0.0, 1.5.0]"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "1.5.0", "2.0.0", "3.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse("2.0.0"), versions["Library"]);
    }

    [Fact]
    public async Task WhenCousinsRequireDifferentMinimums_ThenTheHighestOfTheirLowestVersionsResolves()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Left", "1.0.0"), ("Right", "1.0.0"));
        Write(_firstFeed, "Left", "1.0.0", ("Library", "[1.0.0, )"));
        Write(_firstFeed, "Right", "1.0.0", ("Library", "[1.5.0, )"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "1.5.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.5.0"), versions["Library"]);
    }

    [Fact]
    public async Task WhenCousinsRequireTheSameVersion_ThenItAppearsOnce()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Left", "1.0.0"), ("Right", "1.0.0"));
        Write(_firstFeed, "Left", "1.0.0", ("Library", "[1.0.0, )"));
        Write(_firstFeed, "Right", "1.0.0", ("Library", "[1.0.0, )"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.0.0"), versions["Library"]);
        Assert.Equal(4, versions.Count);
    }

    [Fact]
    public async Task WhenADependencyIsLowerThanTheMinimumADescendantRequires_ThenResolutionFailsWithTheDowngrade()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.0.0]"), ("Middle", "1.0.0"));
        Write(_firstFeed, "Middle", "1.0.0", ("Library", "[2.0.0, )"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.Equal(
            "Detected package downgrade (NU1605): Library from 2.0.0 to 1.0.0: " +
            "Root 1.0.0 -> Middle 1.0.0 -> Library (>= 2.0.0) and Root 1.0.0 -> Library (= 1.0.0).",
            exception.Message);
    }

    [Fact]
    public async Task WhenCousinsRequireDisjointRanges_ThenResolutionFailsWithTheConflictPaths()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Left", "1.0.0"), ("Right", "1.0.0"));
        Write(_firstFeed, "Left", "1.0.0", ("Library", "[1.0.0]"));
        Write(_firstFeed, "Right", "1.0.0", ("Library", "[2.0.0]"));
        WriteVersions(_firstFeed, "Library", "1.0.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.Equal(
            "Version conflict detected for Library (NU1107): " +
            "Root 1.0.0 -> Right 1.0.0 -> Library (= 2.0.0) and Root 1.0.0 -> Left 1.0.0 -> Library (= 1.0.0).",
            exception.Message);
    }

    [Fact]
    public async Task WhenPackagesRequireEachOther_ThenResolutionFailsWithTheCycle()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Left", "1.0.0"));
        Write(_firstFeed, "Left", "1.0.0", ("Right", "1.0.0"));
        Write(_firstFeed, "Right", "1.0.0", ("Left", "1.0.0"));
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.Equal("Cycle detected (NU1108): Root 1.0.0 -> Left 1.0.0 -> Right 1.0.0 -> Left (>= 1.0.0).", exception.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenCousinsRequireVersionsThatDependOnEachOtherTheOtherWayRound_ThenResolutionFailsWithTheUndecidedRequestsInEitherOrder(bool packagingUserFirst)
    {
        // Arrange -- the shape of NuGet.Packaging 4.9.4 (requires NuGet.Packaging.Core) and the NuGet.Packaging.Core 5.11.6 facade (requires NuGet.Packaging)
        (string, string)[] users = [("PackagingUser", "1.0.0"), ("CoreUser", "1.0.0")];
        Write(_firstFeed, RootName, "1.0.0", packagingUserFirst ? users : users.Reverse().ToArray());
        Write(_firstFeed, "PackagingUser", "1.0.0", ("Packaging", "4.9.4"));
        Write(_firstFeed, "CoreUser", "1.0.0", ("Packaging.Core", "5.11.6"));
        Write(_firstFeed, "Packaging", "4.9.4", ("Packaging.Core", "4.9.4"));
        Write(_firstFeed, "Packaging.Core", "4.9.4");
        Write(_firstFeed, "Packaging.Core", "5.11.6", ("Packaging", "5.11.6"));
        Write(_firstFeed, "Packaging", "5.11.6");
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert -- restore's legacy resolver fails as well (NU1106), its newer resolver loads both in 5.11.6
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.Contains(
            "Unable to satisfy conflicting requests for Packaging (NU1106): Root 1.0.0 -> PackagingUser 1.0.0 -> Packaging (>= 4.9.4) " +
            "and Root 1.0.0 -> CoreUser 1.0.0 -> Packaging.Core 5.11.6 -> Packaging (>= 5.11.6).",
            exception.Message);
        Assert.Contains("Unable to satisfy conflicting requests for Packaging.Core (NU1106):", exception.Message);
    }

    [Fact]
    public async Task WhenAPackageDependsDirectlyOnAVersionBelowWhatTheFacadeItAlsoDependsOnRequires_ThenResolutionFailsWithTheDowngrade()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Packaging", "4.9.4"), ("Packaging.Core", "5.11.6"));
        Write(_firstFeed, "Packaging", "4.9.4", ("Packaging.Core", "4.9.4"));
        Write(_firstFeed, "Packaging.Core", "4.9.4");
        Write(_firstFeed, "Packaging.Core", "5.11.6", ("Packaging", "5.11.6"));
        Write(_firstFeed, "Packaging", "5.11.6");
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.StartsWith("Detected package downgrade (NU1605): Packaging from 5.11.6 to 4.9.4:", exception.Message);
    }

    [Theory]
    [InlineData("1.2.0 3.0.0", "1.2.0")]
    [InlineData("0.9.0", "1.0.0")]
    public async Task WhenSeveralFeedsHaveThePackage_ThenTheLowestVersionInTheRangeOfTheFirstFeedWithOneResolves(
        string firstFeedVersions, string expectedVersion)
    {
        // Arrange -- the second feed has a lower version in the range, which counts only when the first feed has none
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.0.0, )"));
        WriteVersions(_firstFeed, "Library", firstFeedVersions.Split(' '));
        WriteVersions(_secondFeed, "Library", "1.0.0", "2.0.0");
        using var resolver = CreateResolver([_firstFeed, _secondFeed]);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse(expectedVersion), versions["Library"]);
    }

    [Fact]
    public async Task WhenTheFirstFeedHasAMatchingVersion_ThenAnUnreachableLaterFeedIsNotQueriedToResolveOrDownload()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.0.0, )"));
        WriteVersions(_firstFeed, "Library", "1.0.0");
        using var resolver = CreateResolver([_firstFeed, "http://127.0.0.1:9/v3/index.json"]);

        // Act
        var versions = await ResolveAsync(resolver);
        await using var package = await resolver.DownloadPackageAsync("Library", versions["Library"]);

        // Assert
        Assert.Equal(NuGetVersion.Parse("1.0.0"), versions["Library"]);
        Assert.True(package.Length > 0);
    }

    [Fact]
    public async Task WhenTheFirstFeedFails_ThenResolutionFailsAndDoesNotFallBackToALaterFeed()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.0.0, )"));
        File.WriteAllText(Path.Combine(_firstFeed, "Library.1.0.0.nupkg"), "not a package");
        WriteVersions(_secondFeed, "Library", "1.0.0");
        using var resolver = CreateResolver([_firstFeed, _secondFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.StartsWith("The feed 'feed0' failed to list the package 'Library': ", exception.Message);
        Assert.Contains("Central Directory corrupt", exception.Message);
    }

    [Fact]
    public async Task WhenAHierarchicalFolderFeedListsABrokenPackage_ThenResolutionFailsWithTheFeedAndTheCause()
    {
        // Arrange -- the layout of a folder feed that nuget add writes, which lists versions by their folders
        var versionDirectory = Directory.CreateDirectory(Path.Combine(_firstFeed, "root", "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(versionDirectory, "root.1.0.0.nupkg"), "not a package");
        File.WriteAllText(Path.Combine(versionDirectory, "root.1.0.0.nupkg.sha512"), "");
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.StartsWith($"The feed 'feed0' lists the package '{RootName}' 1.0.0, but it could not be read: ", exception.Message);
        Assert.Contains("nuspec", exception.Message);
    }

    [Theory]
    [InlineData("1.0.0", "flat/root/index.json")]
    [InlineData(null, "registration/root/index.json")]
    public async Task WhenAFeedFailsToListAPackage_ThenResolutionFailsWithTheFeedAndTheStatusCode(string? version, string failingPath)
    {
        // Arrange
        WriteVersions(_firstFeed, RootName, "1.0.0");
        using var feed = new FakeHttpFeed(_firstFeed)
        {
            Intercept = path => Task.FromResult<HttpStatusCode?>(path == failingPath ? HttpStatusCode.InternalServerError : null),
        };
        using var resolver = CreateResolver([feed.IndexUrl]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver, version));
        Assert.StartsWith($"The feed 'feed0' failed to list the package '{RootName}': ", exception.Message);
        Assert.Contains("500", exception.Message);
    }

    [Fact]
    public async Task WhenAFeedFailsToServeAPackageThatResolutionReads_ThenResolutionFailsWithTheFeedAndTheCauseAndNuGetsRetriesAreLoggedAsWarnings()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0");
        using var feed = new FakeHttpFeed(_firstFeed)
        {
            Intercept = path => Task.FromResult<HttpStatusCode?>(path.EndsWith(".nupkg", StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null),
        };
        var logger = new RecordingLogger();
        using var resolver = CreateResolver([feed.IndexUrl], logger: logger);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.StartsWith($"The feed 'feed0' lists the package '{RootName}' 1.0.0, but it could not be read:", exception.Message);
        Assert.Contains("500", exception.Message);
        Assert.True(logger.Entries.Count(entry => entry.Level == LogLevel.Warning && entry.Message.StartsWith($"Failed to download package '{RootName}.1.0.0'", StringComparison.Ordinal)) > 1);
    }

    [Fact]
    public async Task WhenAFeedFailsToServeAPackageThatIsDownloaded_ThenTheDownloadFailsWithTheFeedAndTheCause()
    {
        // Arrange
        WriteVersions(_firstFeed, RootName, "1.0.0");
        using var feed = new FakeHttpFeed(_firstFeed)
        {
            Intercept = path => Task.FromResult<HttpStatusCode?>(path.EndsWith(".nupkg", StringComparison.Ordinal) ? HttpStatusCode.ServiceUnavailable : null),
        };
        using var resolver = CreateResolver([feed.IndexUrl]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.DownloadPackageAsync(RootName, NuGetVersion.Parse("1.0.0")));
        Assert.StartsWith($"The feed 'feed0' lists the package '{RootName}' 1.0.0, but it could not be read:", exception.Message);
        Assert.Contains("503", exception.Message);
    }

    [Fact]
    public async Task WhenADependencyIsAHostPackage_ThenItIsNeitherLookedUpNorWalkedAndItsRangeIsKept()
    {
        // Arrange -- walking the host package on the feed would fail on its missing dependency
        Write(_firstFeed, RootName, "1.0.0", ("HostLibrary", "[9.0.0, )"));
        Write(_firstFeed, "HostLibrary", "9.0.0", ("Missing", "1.0.0"));
        using var resolver = CreateResolver([_firstFeed], hostDependencies: HostDependencyResolver.FromAssemblies(("HostLibrary", new Version(9, 1, 0))));

        // Act
        var packages = await resolver.ResolveAsync(RootName, "1.0.0");

        // Assert
        Assert.False(DependencyGraphResolver.FlattenDependencies(packages).ContainsKey("HostLibrary"));
        Assert.Equal([VersionRange.Parse("[9.0.0, )")], DependencyGraphResolver.FlattenRequirements(packages)["HostLibrary"]);
    }

    [Fact]
    public async Task WhenADescendantRequiresMoreOfAHostPackageThanAnAncestor_ThenItIsNoDowngradeAndBothRangesAreKeptForTheMajorAndMinorCheck()
    {
        // Arrange -- the host's 9.0.5 is below 9.0.7, which restore would report as a downgrade of a package
        Write(_firstFeed, RootName, "1.0.0", ("HostLibrary", "[8.0.0]"), ("Middle", "1.0.0"));
        Write(_firstFeed, "Middle", "1.0.0", ("HostLibrary", "[9.0.7, )"));
        using var resolver = CreateResolver([_firstFeed], hostDependencies: HostDependencyResolver.FromAssemblies(("HostLibrary", new Version(9, 0, 5))));

        // Act
        var packages = await resolver.ResolveAsync(RootName, "1.0.0");

        // Assert
        Assert.Equal(
            ["[8.0.0, 8.0.0]", "[9.0.7, )"],
            DependencyGraphResolver.FlattenRequirements(packages)["HostLibrary"].Select(range => range.ToNormalizedString()).Order());
    }

    [Theory]
    [InlineData("[8.0.0, )", null)]
    [InlineData("[99.0.0, )", "The package 'System.Text.Json' is required in version 99.0.0, but the host provides its assembly in version")]
    public async Task WhenADependencyIsASharedFrameworkPackage_ThenItIsNotLookedUpAndANewerMajorOrMinorVersionFails(string range, string? expectedMessage)
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("System.Text.Json", range));
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var exception = await Record.ExceptionAsync(() => ResolveAsync(resolver));

        // Assert
        if (expectedMessage is null)
        {
            Assert.Null(exception);
        }
        else
        {
            Assert.StartsWith(expectedMessage, Assert.IsType<InvalidOperationException>(exception).Message);
        }
    }

    [Fact]
    public async Task WhenADependencyIsAnAssemblyOfTheHostApplication_ThenItIsLookedUp()
    {
        // Arrange -- Library is an assembly in the host application's directory, not in the shared framework
        var coreLibrary = typeof(object).Assembly;
        var requiredVersion = $"{coreLibrary.GetName().Version!.Major}.{coreLibrary.GetName().Version!.Minor + 1}.0";
        Write(_firstFeed, RootName, "1.0.0", ("Library", $"[{requiredVersion}, )"));
        WriteVersions(_firstFeed, "Library", requiredVersion);
        var trustedPlatformAssemblies = new TrustedPlatformAssemblies(
            new Dictionary<string, string> { ["Library"] = coreLibrary.Location },
            Path.GetDirectoryName(coreLibrary.Location) + Path.DirectorySeparatorChar);
        using var resolver = CreateResolver([_firstFeed], trustedPlatformAssemblies: trustedPlatformAssemblies);

        // Act
        var versions = await ResolveAsync(resolver);

        // Assert
        Assert.Equal(NuGetVersion.Parse(requiredVersion), versions["Library"]);
    }

    [Theory]
    [InlineData("net472", "net472", false)]
    [InlineData("next", null, true)]
    [InlineData("current", "next", false)]
    public async Task WhenTheResolvedVersionHasNoAssemblyFolderForACompatibleFramework_ThenResolutionFailsAndOtherwiseItResolves(
        string dependencyGroupFramework, string? assemblyFramework, bool resolves)
    {
        // Arrange -- the first case is a .NET Framework-only package, which restore accepts with a warning (NU1701)
        Write(_firstFeed, RootName, "1.0.0", ("Library", "[1.0.0, )"));
        TestPackageWriter.Write(_firstFeed, "Library", "1.0.0", null, ToFolderName(dependencyGroupFramework), ("Other", "1.0.0"));
        if (assemblyFramework is not null)
        {
            TestPackageWriter.AddFile(_firstFeed, "Library", "1.0.0", $"lib/{ToFolderName(assemblyFramework)}/Library.dll", "");
        }

        WriteVersions(_firstFeed, "Library", "1.1.0");
        WriteVersions(_firstFeed, "Other", "1.0.0");
        using var resolver = CreateResolver([_firstFeed]);

        // Act
        var exception = await Record.ExceptionAsync(() => ResolveAsync(resolver));

        // Assert
        if (resolves)
        {
            Assert.Null(exception);
        }
        else
        {
            Assert.Equal(
                $"The package 'Library' 1.0.0 has no lib or ref folder compatible with {TestPackageWriter.CurrentFramework}.",
                Assert.IsType<InvalidOperationException>(exception).Message);
        }
    }

    [Fact]
    public async Task WhenADependencyIsOnNoFeed_ThenResolutionFailsWithItsPath()
    {
        // Arrange
        Write(_firstFeed, RootName, "1.0.0", ("Middle", "1.0.0"));
        Write(_firstFeed, "Middle", "1.0.0", ("Missing", "[1.0.0, )"));
        using var resolver = CreateResolver([_firstFeed]);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ResolveAsync(resolver));
        Assert.Equal("The package 'Missing' could not be found: Root 1.0.0 -> Middle 1.0.0 -> Missing (>= 1.0.0).", exception.Message);
    }

    [Theory]
    [InlineData(false, "flat/")]
    [InlineData(true, "flat/")]
    [InlineData(true, ".nupkg")]
    public async Task WhenTheLoadIsCanceledWhileAFeedRequestHangs_ThenResolutionAndDownloadThrowOperationCanceled(bool download, string hangingPathPart)
    {
        // Arrange
        WriteVersions(_firstFeed, RootName, "1.0.0");
        var requestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var feed = new FakeHttpFeed(_firstFeed);
        feed.Intercept = async path =>
        {
            // The first request with "flat/" lists the versions, which also precedes a download.
            if (path.Contains(hangingPathPart, StringComparison.Ordinal))
            {
                requestReceived.TrySetResult();
                await feed.Disposed;
            }

            return null;
        };
        using var cancellationTokenSource = new CancellationTokenSource();
        using var resolver = CreateResolver([feed.IndexUrl], cancellationToken: cancellationTokenSource.Token);

        // Act
        var operation = download ? resolver.DownloadPackageAsync(RootName, NuGetVersion.Parse("1.0.0")) : (Task)ResolveAsync(resolver);
        await requestReceived.Task;
        await cancellationTokenSource.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
    }

    public void Dispose()
    {
        Directory.Delete(_firstFeed, recursive: true);
        Directory.Delete(_secondFeed, recursive: true);
    }

    private static async Task<Dictionary<string, NuGetVersion>> ResolveAsync(DependencyGraphResolver resolver, string? version = "1.0.0")
    {
        return DependencyGraphResolver.FlattenDependencies(await resolver.ResolveAsync(RootName, version));
    }

    private static DependencyGraphResolver CreateResolver(
        string[] feedUrls,
        bool includePrerelease = false,
        HostDependencyResolver? hostDependencies = null,
        TrustedPlatformAssemblies? trustedPlatformAssemblies = null,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var feeds = feedUrls.Select((url, index) => new NuGetFeed($"feed{index}", url)).ToList();
        return new DependencyGraphResolver(
            feeds, hostDependencies ?? HostDependencyResolver.FromAssemblies(), trustedPlatformAssemblies ?? TrustedPlatformAssemblies.Current,
            includePrerelease, logger ?? NullLogger.Instance, cancellationToken);
    }

    private static void Write(string feedDirectory, string packageName, string version, params (string PackageName, string Range)[] dependencies)
    {
        TestPackageWriter.Write(feedDirectory, packageName, version, null, dependencies);
    }

    private static void WriteWithAssembly(string feedDirectory, string packageName, string version, string targetFramework)
    {
        TestPackageWriter.Write(feedDirectory, packageName, version, null, targetFramework);
        TestPackageWriter.AddFile(feedDirectory, packageName, version, $"lib/{targetFramework}/{packageName}.dll", "");
    }

    private static string ToFolderName(string framework) => framework switch
    {
        "current" => TestPackageWriter.CurrentFramework,
        "next" => TestPackageWriter.NextFramework,
        _ => framework
    };

    private static void WriteVersions(string feedDirectory, string packageName, params string[] versions)
    {
        foreach (var version in versions)
        {
            Write(feedDirectory, packageName, version);
        }
    }

    private static string CreateDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DependencyGraphResolution_" + Guid.NewGuid().ToString("N"))).FullName;
    }
}
