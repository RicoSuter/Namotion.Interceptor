using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.AspNetCore.Tests.Models;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Validation;

namespace Namotion.Interceptor.AspNetCore.Tests;

public class SubjectWebApiValidationTests
{
    [Fact]
    public async Task WhenContextHasDataAnnotationValidationAndValueIsInvalid_ThenReturnsBadRequestWithErrors()
    {
        // Arrange
        var machine = CreateMachine(context => context.WithDataAnnotationValidation());
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["boiler.targetTemperature"] = 120.0
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Property updates have invalid values.", problem?["detail"]?.GetValue<string>());
        var errors = problem?["errors"]?["boiler.targetTemperature"]?.AsArray();
        Assert.NotNull(errors);
        Assert.Single(errors);
        Assert.Contains("85", errors[0]?.GetValue<string>());
        Assert.Equal(90.0, machine.Boiler.TargetTemperature);
    }

    [Fact]
    public async Task WhenValidatorIsRegisteredInDependencyInjectionAndValueIsInvalid_ThenReturnsBadRequestWithErrors()
    {
        // Arrange
        var machine = CreateMachine();
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine,
            services => services.AddSingleton<IPropertyValidator, DataAnnotationsValidator>());

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["boiler.targetTemperature"] = 120.0
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Single(problem?["errors"]?["boiler.targetTemperature"]?.AsArray() ?? []);
        Assert.Equal(90.0, machine.Boiler.TargetTemperature);
    }

    [Fact]
    public async Task WhenSameValidatorIsRegisteredInContextAndDependencyInjection_ThenValidatorRunsOnce()
    {
        // Arrange
        var validator = new CountingValidator();
        var machine = CreateMachine(context => context.WithService<IPropertyValidator>(() => validator));
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine,
            services => services.AddSingleton<IPropertyValidator>(validator));

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["name"] = "Updated"
        });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, validator.Count);
    }

    [Fact]
    public async Task WhenSetterThrowsValidationException_ThenReturnsBadRequestWithErrors()
    {
        // Arrange
        var machine = CreateMachine(context => context.WithService(() => new RejectingWriteInterceptor()));
        await using var server = await SubjectWebApiTestServer<Machine>.StartAsync(machine);

        // Act
        var response = await server.Client.PostAsJsonAsync("api/subject", new Dictionary<string, object>
        {
            ["name"] = RejectingWriteInterceptor.RejectedValue
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal("Property updates have invalid values.", problem?["detail"]?.GetValue<string>());
        var errors = problem?["errors"]?["name"]?.AsArray();
        Assert.NotNull(errors);
        Assert.Equal(RejectingWriteInterceptor.ErrorMessage, Assert.Single(errors)?.GetValue<string>());
        Assert.Equal("Machine", machine.Name);
    }

    private static Machine CreateMachine(Func<IInterceptorSubjectContext, IInterceptorSubjectContext>? configure = null)
    {
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        return new Machine(configure?.Invoke(context) ?? context);
    }

    private sealed class CountingValidator : IPropertyValidator
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public IEnumerable<ValidationResult> Validate<TProperty>(in PropertyValidationContext<TProperty> context)
        {
            Interlocked.Increment(ref _count);
            return [];
        }
    }

    private sealed class RejectingWriteInterceptor : IWriteInterceptor
    {
        public const string RejectedValue = "rejected";
        public const string ErrorMessage = "The value is rejected.";

        public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
        {
            if (context.NewValue is RejectedValue)
            {
                throw new ValidationException(ErrorMessage);
            }

            next(ref context);
        }
    }
}
