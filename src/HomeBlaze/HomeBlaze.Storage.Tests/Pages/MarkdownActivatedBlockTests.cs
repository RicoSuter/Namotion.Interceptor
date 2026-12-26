using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>
/// The service of an activated subject runs only for a block that is on the page. A subject that a parse creates and
/// does not publish never creates one, even for a moment.
/// </summary>
public class MarkdownActivatedBlockTests : IAsyncLifetime
{
    private const string ActivatableType = "HomeBlaze.Storage.Tests.Pages.TestActivatable";

    private readonly TestActivationLog _log = new();
    private MarkdownPageFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = await MarkdownPageFixture.CreateAsync(services => services.AddSingleton(_log));
        await _fixture.StartHostedServicesAsync();
    }

    public Task DisposeAsync() => _fixture.StopHostedServicesAsync();

    [Fact]
    public async Task WhenValidBlockIsAdded_ThenItsServiceIsCreated()
    {
        // Act
        var page = await _fixture.AddPageAsync("page.md", $":: {ActivatableType}#device Level=1\n::");

        // Assert
        var device = page.Children["device"];
        await AsyncTestHelpers.WaitUntilAsync(() => _log.CreatedFor.Contains(device));
        Assert.Single(device.GetHostedServiceAttachments());
    }

    [Fact]
    public async Task WhenAValueOfANewBlockDoesNotFit_ThenNoServiceIsCreated()
    {
        // Arrange
        var content = $":: {ActivatableType}#device\n```json\n{{ \"Level\": \"high\" }}\n```\n::";

        // Act - each parse creates the subject, activates it and releases it again.
        MarkdownFile? page = null;
        for (var parse = 0; parse < 50; parse++)
        {
            if (page is null)
            {
                page = await _fixture.AddPageAsync("page.md", content);
            }
            else
            {
                await _fixture.UpdatePageAsync(page, content);
            }
        }

        // Assert - a start that was going to run had the time of a whole test to do so.
        await _fixture.UpdatePageAsync(page!, $":: {ActivatableType}#device Level=1\n::");
        var device = page!.Children["device"];
        await AsyncTestHelpers.WaitUntilAsync(() => _log.CreatedFor.Contains(device));
        Assert.Equal([device], _log.CreatedFor);
    }

    [Fact]
    public async Task WhenAValueOfANewBlockDoesNotFitInAPageParsedBeforeItIsAttached_ThenNoServiceIsCreated()
    {
        // Arrange
        var content = $":: {ActivatableType}#device\n```json\n{{ \"Level\": \"high\" }}\n```\n::";

        // Act - as the storage loads a new file: the page is parsed before it is in the graph.
        for (var parse = 0; parse < 50; parse++)
        {
            await _fixture.AddPageParsedBeforeAttachAsync("page.md", content);
        }

        // Assert - a start that was going to run had the time of a whole test to do so.
        var page = await _fixture.AddPageParsedBeforeAttachAsync("page.md", $":: {ActivatableType}#device Level=1\n::");
        var device = page.Children["device"];
        await AsyncTestHelpers.WaitUntilAsync(() => _log.CreatedFor.Contains(device));
        Assert.Equal([device], _log.CreatedFor);
    }
}
