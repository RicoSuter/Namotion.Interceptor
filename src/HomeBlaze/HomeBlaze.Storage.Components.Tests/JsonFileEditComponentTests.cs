using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Storage.Components.Files;
using HomeBlaze.Storage.Files;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Xunit;

namespace HomeBlaze.Storage.Components.Tests;

public class JsonFileEditComponentTests
{
    [Fact]
    public async Task WhenTheFileIsStillBeingRead_ThenTheEditorIsNotShownYet()
    {
        // Arrange
        var readGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var file = new JsonFile(new FakeStorageContainer("{}"u8.ToArray()) { ReadGate = readGate.Task }, "Plain.json");
        await using var services = new ServiceCollection().AddLogging().AddSingleton<IJSRuntime, UnusedJsRuntime>()
            .AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            // Act
            var component = renderer.BeginRenderingComponent<JsonFileEditComponent>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(JsonFileEditComponent.Subject)] = file }));
            var htmlWhileReading = component.ToHtmlString();
            readGate.SetResult();
            await component.QuiescenceTask;
            var htmlAfterReading = component.ToHtmlString();

            // Assert -- an editor shown earlier starts empty, and saving it empties the file
            Assert.DoesNotContain("json-editor", htmlWhileReading);
            Assert.Contains("json-editor", htmlAfterReading);
        });
    }

    private sealed class UnusedJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new NotSupportedException();
    }
}
