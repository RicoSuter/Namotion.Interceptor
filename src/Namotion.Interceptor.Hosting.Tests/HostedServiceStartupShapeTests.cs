using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Hosting.Tests.Models;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Hosting.Tests;

/// <summary>
/// Starts for subjects entering the graph together must overlap, not run one after another. Each start
/// is enqueued on its own slot's queue and nothing awaits them in turn; an earlier implementation
/// posted every start to one shared consumer loop and paid them in series.
/// </summary>
/// <remarks>
/// Asserted by making overlap the only way the test can finish rather than by timing it. Every subject
/// reports arrival in its own <c>StartAsync</c> and then waits for all the others to arrive, so the run
/// completes only if all of them are inside <c>StartAsync</c> at once. Serialized starts cannot reach
/// the second arrival, because the first is still waiting.
/// <para>
/// A ratio of elapsed times was tried first and was wrong: thirty two subjects against one measured a
/// ratio near 1.0 on a developer machine and 5.4 on a two core continuous integration runner, so any
/// tolerance wide enough to be stable there was close to the signal it was meant to detect. This
/// version has no tolerance and no timing dependence, and it does not care how long a start takes.
/// </para>
/// <para>
/// The waits are asynchronous rather than blocking, so thirty two pending starts occupy no thread pool
/// threads. A blocking version starves a small runner and fails for a reason unrelated to the property.
/// </para>
/// <para>
/// This pins that starts overlap, and nothing else. It does not pin that each slot's own transitions
/// are serialized, which
/// <see cref="HostedServiceSlotTests.WhenTransitionsAreEnqueuedConcurrently_ThenTheyNeverOverlap"/>
/// covers.
/// </para>
/// </remarks>
public class HostedServiceStartupShapeTests
{
    private const int ManySubjects = 32;

    [Fact]
    public async Task WhenManySubjectsEnterTheGraphTogether_ThenTheirStartsOverlap()
    {
        // Arrange
        var (host, context) = await HostingTestHost.StartAsync();

        try
        {
            var graph = new StartupShapeGraph(context);
            var rendezvous = new StartupRendezvous(ManySubjects);

            var children = new StartupShapeSubject[ManySubjects];
            for (var index = 0; index < ManySubjects; index++)
            {
                children[index] = new StartupShapeSubject { Rendezvous = rendezvous };
            }

            // Act
            graph.Children = children;

            // Assert - completes only when every subject is inside StartAsync at the same time.
            // Serialized starts never reach the second arrival, so this is the whole assertion.
            await rendezvous.WaitForAllAsync(TestTimeouts.Default);
        }
        finally
        {
            await host.StopAsync();
            host.Dispose();
        }
    }
}
