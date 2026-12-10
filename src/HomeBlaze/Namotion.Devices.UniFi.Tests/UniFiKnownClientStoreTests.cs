using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.UniFi.Tests.Testing;
using Xunit;

namespace Namotion.Devices.UniFi.Tests;

public sealed class UniFiKnownClientStoreTests : IDisposable
{
    private const string ClientMac = "BB:00:00:00:00:01";
    private const string OtherClientMac = "BB:00:00:00:00:02";

    private static readonly DateTimeOffset PollTime = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "unifi-store-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }

    private sealed class CountingStore : IUniFiKnownClientStore
    {
        internal int SaveCount { get; private set; }

        internal KnownClientFile? LastSaved { get; private set; }

        public KnownClientFile Load(out bool isCorrupt)
        {
            isCorrupt = false;
            return new KnownClientFile(null, []);
        }

        public void Save(KnownClientFile file)
        {
            SaveCount++;
            LastSaved = file;
        }
    }

    private static (UniFiConsole Console, CountingStore Store, FakeTimeProvider Time) CreateConsole()
    {
        var time = new FakeTimeProvider(PollTime);
        var store = new CountingStore();
        return (new UniFiConsole { TimeProvider = time, KnownClientStore = store }, store, time);
    }

    [Fact]
    public void WhenClientsAreSavedAndLoaded_ThenTheyRoundTrip()
    {
        // Arrange
        var path = Path.Combine(_directory, "UniFi", "file.json");
        var store = new UniFiKnownClientStore(path);
        var file = new KnownClientFile("site-1", [new KnownClient(ClientMac, "Phone", PollTime), new KnownClient(OtherClientMac, null, PollTime.AddDays(-1))]);

        // Act
        store.Save(file);
        var loaded = store.Load(out var isCorrupt);

        // Assert
        Assert.False(isCorrupt);
        Assert.Equal("site-1", loaded.SiteId);
        Assert.Equal(file.Clients, loaded.Clients);
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void WhenTheFileIsMissingOrCorrupt_ThenLoadReturnsNoClients()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        var corruptPath = Path.Combine(_directory, "corrupt.json");
        File.WriteAllText(corruptPath, "{ not json");

        // Act
        var missing = new UniFiKnownClientStore(Path.Combine(_directory, "missing.json")).Load(out var isMissingCorrupt);
        var corrupt = new UniFiKnownClientStore(corruptPath).Load(out var isCorrupt);

        // Assert
        Assert.Empty(missing.Clients);
        Assert.False(isMissingCorrupt);
        Assert.Empty(corrupt.Clients);
        Assert.True(isCorrupt);
    }

    [Fact]
    public void WhenAPathIsGiven_ThenTheFileNameReplacesEveryCharacterOutsideLettersDigitsDashAndUnderscore()
    {
        // Act
        var fileName = UniFiKnownClientStore.GetFileName("/Devices/UniFi Console-1/a_b.c");

        // Assert
        Assert.Equal("_Devices_UniFi_Console-1_a_b_c", fileName);
    }

    [Fact]
    public void WhenKnownClientsAreRestored_ThenEachExistsWithUnknownPresence()
    {
        // Arrange
        var (console, _, _) = CreateConsole();
        var lastSeen = PollTime.AddDays(-2);

        // Act
        console.RestoreKnownClients(new KnownClientFile("site-1", [new KnownClient(ClientMac, "Phone", lastSeen)]));

        // Assert
        var client = Assert.Single(console.Clients).Value;
        Assert.Equal(ClientMac, client.MacAddress);
        Assert.Null(client.IsPresent);
        Assert.Equal("Phone", client.Name);
        Assert.Equal(lastSeen, client.LastSeen);
    }

    [Fact]
    public void WhenARestoredClientIsListed_ThenTheSameInstanceIsUpdated()
    {
        // Arrange
        var (console, _, _) = CreateConsole();
        console.RestoreKnownClients(new KnownClientFile(null, [new KnownClient(ClientMac, "Phone", PollTime.AddDays(-2))]));
        var client = console.Clients[ClientMac];

        // Act
        console.ApplySnapshot(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));

        // Assert
        Assert.Same(client, Assert.Single(console.Clients).Value);
        Assert.True(client.IsPresent);
        Assert.Equal(PollTime, client.LastSeen);
    }

    [Fact]
    public void WhenAClientStaysPresentForMoreThanADay_ThenItsLastSeenIsSavedOnceADay()
    {
        // Arrange
        var (console, store, time) = CreateConsole();
        var snapshot = Snapshots.Create(clients: [Snapshots.Client(ClientMac)]);
        console.ApplySnapshot(snapshot);
        var saveCount = store.SaveCount;

        // Act
        time.Advance(TimeSpan.FromHours(23));
        console.ApplySnapshot(snapshot);
        var countAfter23Hours = store.SaveCount;
        time.Advance(TimeSpan.FromHours(2));
        console.ApplySnapshot(snapshot);
        var countAfter25Hours = store.SaveCount;
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Equal(saveCount, countAfter23Hours);
        Assert.Equal(saveCount + 1, countAfter25Hours);
        Assert.Equal(countAfter25Hours, store.SaveCount);
        Assert.Equal(PollTime.AddHours(25), Assert.Single(store.LastSaved!.Clients).LastSeen);
    }

    [Fact]
    public void WhenAClientWasUnseenFor30Days_ThenTheNextSnapshotDropsIt()
    {
        // Arrange
        var (console, store, time) = CreateConsole();
        console.RestoreKnownClients(new KnownClientFile(null, [new KnownClient(ClientMac, "Phone", PollTime), new KnownClient(OtherClientMac, "Tablet", PollTime.AddDays(10))]));
        time.Advance(TimeSpan.FromDays(30));

        // Act
        console.ApplySnapshot(Snapshots.Create());
        var keptAtExactly30Days = console.Clients.ContainsKey(ClientMac);
        time.Advance(TimeSpan.FromSeconds(1));
        console.ApplySnapshot(Snapshots.Create());

        // Assert
        Assert.True(keptAtExactly30Days);
        Assert.Equal([OtherClientMac], console.Clients.Keys);
        Assert.Equal([OtherClientMac], store.LastSaved!.Clients.Select(known => known.MacAddress));
    }

    [Fact]
    public void WhenAClientAppearsOrLeaves_ThenTheStoreIsWritten()
    {
        // Arrange
        var (console, store, _) = CreateConsole();

        // Act
        console.ApplySnapshot(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));
        var countAfterAppearing = store.SaveCount;
        console.ApplySnapshot(Snapshots.Create());

        // Assert
        Assert.Equal(1, countAfterAppearing);
        Assert.Equal(2, store.SaveCount);
        Assert.Equal(PollTime, Assert.Single(store.LastSaved!.Clients).LastSeen);
    }

    [Fact]
    public void WhenNothingChanges_ThenTheStoreIsNotWritten()
    {
        // Arrange
        var (console, store, time) = CreateConsole();
        var snapshot = Snapshots.Create(clients: [Snapshots.Client(ClientMac)]);
        console.ApplySnapshot(snapshot);
        var saveCount = store.SaveCount;

        // Act
        time.Advance(TimeSpan.FromMinutes(1));
        console.ApplySnapshot(snapshot);

        // Assert
        Assert.Equal(saveCount, store.SaveCount);
    }

    [Fact]
    public void WhenTheSiteIdChangesOrTheConsoleStops_ThenTheStoreIsWrittenWithTheSiteId()
    {
        // Arrange
        var (console, store, _) = CreateConsole();
        console.ApplySnapshot(Snapshots.Create());

        // Act
        console.SiteId = "site-1";
        console.ApplySnapshot(Snapshots.Create());
        var countAfterSiteChange = store.SaveCount;
        console.SaveKnownClients();

        // Assert
        Assert.Equal("site-1", store.LastSaved!.SiteId);
        Assert.Equal(countAfterSiteChange + 1, store.SaveCount);
    }

    [Fact]
    public void WhenThereIsNoStore_ThenSnapshotsAndStopDoNotSave()
    {
        // Arrange
        var console = new UniFiConsole { TimeProvider = new FakeTimeProvider(PollTime) };

        // Act
        console.ApplySnapshot(Snapshots.Create(clients: [Snapshots.Client(ClientMac)]));
        console.SaveKnownClients();

        // Assert
        Assert.Null(console.KnownClientStore);
        Assert.Single(console.Clients);
    }
}
