using Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading;

public class OpcUaSubjectLoaderCommitCostTests : OpcUaSubjectLoaderTestsBase
{
    private const int MachineCount = 1000;

    public enum Removal
    {
        Area,
        AreaWithNewSubjects,
        EverySecondMachine,
        EverySecondMachineWithNewSubjects
    }

    [Theory]
    [InlineData(Removal.Area)]
    [InlineData(Removal.AreaWithNewSubjects)]
    [InlineData(Removal.EverySecondMachine)]
    [InlineData(Removal.EverySecondMachineWithNewSubjects)]
    public async Task WhenTheApplicationRemovesManySubjectsDuringAReload_ThenTheReloadDoesNotCostMore(Removal removal)
    {
        // Act: measured by allocations, because every subject that the commit checks in vain allocates.
        var allocatedWithoutRemoval = await MeasureReloadAsync(removal, isRemoved: false);
        var allocatedWithRemoval = await MeasureReloadAsync(removal, isRemoved: true);

        // Assert: checking all subjects for each binding would take several times as much.
        Assert.InRange(allocatedWithRemoval, 0, allocatedWithoutRemoval * 3 / 2);
    }

    private async Task<long> MeasureReloadAsync(Removal removal, bool isRemoved)
    {
        // Arrange
        var root = new CyclicNode("Root");
        var area = new CyclicNode("Area");
        var machines = Enumerable.Range(0, MachineCount).Select(i => new CyclicNode($"Machine{i}")).ToArray();
        List<CyclicNode> nodes = [root, area, .. machines];
        root.First = area;
        area.Items = machines;

        var subject = new CyclicSubject(CreateSubjectContext());
        var (loader, _, _) = CreateLoaderFor(subject);
        await LoadAsync(null);

        if (removal is Removal.AreaWithNewSubjects or Removal.EverySecondMachineWithNewSubjects)
        {
            foreach (var machine in machines)
            {
                machine.First = new CyclicNode($"{machine.Id}.First");
                nodes.Add(machine.First);
            }
        }

        // Act: the variables are browsed for attributes once every subject is found, so all bindings are queued.
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        await LoadAsync(isRemoved ? Remove : null);
        return GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        async Task LoadAsync(Action? whenVariablesAreBrowsed)
        {
            var browseTree = CyclicNode.CreateBrowseTree(nodes);
            var mockSession = CreateMockSession();
            SetupBrowseAsync(mockSession, nodeId =>
            {
                if (nodeId == root.NameNodeId)
                {
                    whenVariablesAreBrowsed?.Invoke();
                }
                return CreateBrowseResult(browseTree, nodeId);
            });
            await loader.LoadSubjectAsync(subject, root.CreateReference("Root"), mockSession.Object, CancellationToken.None);
        }

        void Remove()
        {
            if (removal is Removal.EverySecondMachine or Removal.EverySecondMachineWithNewSubjects)
            {
                subject.First!.Items = [.. subject.First.Items!.Where((_, i) => i % 2 == 0)];
            }
            else
            {
                subject.First = null;
            }
        }
    }
}
