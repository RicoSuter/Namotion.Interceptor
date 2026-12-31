using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.AspNetCore.Tests.Models;

namespace Namotion.Interceptor.AspNetCore.Tests;

public class SubjectWebApiOpenApiTests
{
    [Fact]
    public async Task WhenDescribingPostEndpoint_ThenSuccessResponseHasNoBody()
    {
        // Arrange
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(new Machine());
        var provider = server.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();

        // Act
        var postDescription = provider.ApiDescriptionGroups.Items
            .SelectMany(group => group.Items)
            .Single(description => description.HttpMethod == "POST");
        var successResponse = postDescription.SupportedResponseTypes.Single(response => response.StatusCode == 200);

        // Assert
        Assert.Equal(typeof(void), successResponse.Type);
        Assert.Empty(successResponse.ApiResponseFormats);
    }
}
