using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Namotion.Interceptor;
using Namotion.Interceptor.AspNetCore.Extensions;
using Namotion.Interceptor.Connectors.Paths;
using Namotion.Interceptor.Connectors.Updates;
using Namotion.Interceptor.Validation;

// ReSharper disable once CheckNamespace
namespace Microsoft.Extensions.DependencyInjection;

public static class SubjectAspNetCoreServiceCollection
{
    private static ISubjectUpdateProcessor[] DefaultProcessors { get; } = [JsonCamelCasePathProcessor.Instance];
    
    public static IEndpointRouteBuilder MapSubjectWebApis<TSubject>(this IEndpointRouteBuilder builder, string path)
        where TSubject : class, IInterceptorSubject
    {
        return builder.MapSubjectWebApis<TSubject>(sp => sp.GetRequiredService<TSubject>(), path);
    }

    public static IEndpointRouteBuilder MapSubjectWebApis<TSubject>(this IEndpointRouteBuilder builder,
        Func<IServiceProvider, IInterceptorSubject> subjectSelector, string path)
        where TSubject : class, IInterceptorSubject
    {
        builder
            .MapGet(path, 
                Ok<JsonObject>(HttpContext context) =>
                {
                    var subject = subjectSelector(context.RequestServices);
                    var jsonOptions = context.RequestServices.GetRequiredService<IOptions<JsonOptions>>();
                    return TypedResults.Ok(subject.ToJsonObject(jsonOptions.Value.JsonSerializerOptions));
                })
            .Produces<TSubject>()
            .WithTags(typeof(TSubject).Name);

        builder
            .MapPost(path, 
                IResult(
                    [FromBody] Dictionary<string, JsonElement> updates,
                    [FromServices] IEnumerable<IPropertyValidator> propertyValidators,
                    HttpContext context) =>
                {
                    var subject = subjectSelector(context.RequestServices);
                    return UpdatePropertyValues(subject, updates, propertyValidators);
                })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithTags(typeof(TSubject).Name);

        builder
            .MapGet(path + "/structure",
                Ok<SubjectUpdate>(HttpContext context) =>
                {
                    var subject = subjectSelector(context.RequestServices);
                    return TypedResults.Ok(SubjectUpdate
                        .CreateCompleteUpdate(subject, DefaultProcessors));
                })
            .Produces<SubjectUpdate>()
            .WithTags(typeof(TSubject).Name);
        
        return builder;
    }
    
    private static IResult UpdatePropertyValues<TSubject>(
        TSubject root,
        [FromBody] Dictionary<string, JsonElement> updates,
        [FromServices] IEnumerable<IPropertyValidator> propertyValidators)
        where TSubject : class, IInterceptorSubject
    {
        try
        {
            var resolvedUpdates = updates
                .Select(t =>
                {
                    var (subject, property) = root.FindPropertyFromJsonPath(t.Key);
                    return new
                    {
                        t.Key,
                        Value = subject is not null ? t.Value.Deserialize(property.Type) : null,
                        Subject = subject,
                        Property = property
                    };
                })
                .ToArray();

            // check not found
            var unknownPaths = resolvedUpdates.Where(u => u.Subject is null).Select(u => u.Key).ToArray();
            if (unknownPaths.Any())
            {
                return TypedResults.BadRequest(new ProblemDetails
                {
                    Detail = "Unknown property paths.",
                    Extensions =
                    {
                        { "unknownPaths", unknownPaths }
                    }
                });
            }

            // check not read-only
            var readOnlyPaths = resolvedUpdates.Where(u => u.Property.SetValue is null).Select(u => u.Key).ToArray();
            if (readOnlyPaths.Any())
            {
                return TypedResults.BadRequest(new ProblemDetails
                {
                    Detail = "Attempted to change read only property.",
                    Extensions =
                    {
                        { "readOnlyPaths", readOnlyPaths }
                    }
                });
            }

            // validate update value
            Dictionary<string, List<string?>>? errors = null;
            var serviceValidators = propertyValidators as IPropertyValidator[] ?? propertyValidators.ToArray();
            foreach (var update in resolvedUpdates)
            {
                var validationContext = new PropertyValidationContext<object?>(
                    new PropertyReference(update.Subject!, update.Property.Name),
                    update.Value,
                    ChangeOrigin.Local);

                // The subject's own context validators are the ones its setter enforces; validators
                // registered in both places run once.
                var contextValidators = update.Subject!.Context.GetServices<IPropertyValidator>();

                List<string?>? updateErrors = null;
                foreach (var validator in contextValidators)
                {
                    CollectValidationErrors(validator, validationContext, ref updateErrors);
                }

                foreach (var validator in serviceValidators)
                {
                    if (!ContainsReference(contextValidators, validator))
                    {
                        CollectValidationErrors(validator, validationContext, ref updateErrors);
                    }
                }

                if (updateErrors is not null)
                {
                    errors ??= new Dictionary<string, List<string?>>();
                    errors.Add(update.Key, updateErrors);
                }
            }

            if (errors is not null)
            {
                return CreateInvalidValuesResult(errors);
            }

            // write updates
            foreach (var update in resolvedUpdates)
            {
                try
                {
                    update.Property.SetValue?.Invoke(update.Subject!, update.Value);
                }
                catch (ValidationException exception)
                {
                    return CreateInvalidValuesResult(new Dictionary<string, List<string?>>
                    {
                        { update.Key, GetErrorMessages(exception) }
                    });
                }
            }

            return TypedResults.Ok();
        }
        catch (JsonException)
        {
            return TypedResults.BadRequest(new ProblemDetails
            {
                Detail = "Invalid property value."
            });
        }
    }

    private static void CollectValidationErrors(
        IPropertyValidator validator,
        in PropertyValidationContext<object?> validationContext,
        ref List<string?>? errors)
    {
        foreach (var result in validator.Validate(in validationContext))
        {
            errors ??= [];
            errors.Add(result.ErrorMessage);
        }
    }

    private static bool ContainsReference(ImmutableArray<IPropertyValidator> validators, IPropertyValidator validator)
    {
        foreach (var candidate in validators)
        {
            if (ReferenceEquals(candidate, validator))
            {
                return true;
            }
        }

        return false;
    }

    private static List<string?> GetErrorMessages(ValidationException exception)
    {
        // The validation interceptor joins the messages of all failed validators with line breaks.
        var messages = exception.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return messages.Length > 0 ? [..messages] : [exception.Message];
    }

    private static BadRequest<ProblemDetails> CreateInvalidValuesResult(Dictionary<string, List<string?>> errors)
    {
        return TypedResults.BadRequest(new ProblemDetails
        {
            Detail = "Property updates have invalid values.",
            Extensions =
            {
                { "errors", errors }
            }
        });
    }
}

