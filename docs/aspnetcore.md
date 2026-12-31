# Namotion.Interceptor.AspNetCore

ASP.NET Core integration for exposing interceptor subjects as REST APIs with automatic JSON serialization and validation.

## Getting Started

### Installation

Add the `Namotion.Interceptor.AspNetCore` package to your ASP.NET Core project:

```xml
<PackageReference Include="Namotion.Interceptor.AspNetCore" />
```

### Basic Usage

Map your subject to REST endpoints using `MapSubjectWebApis`:

```csharp
var builder = WebApplication.CreateBuilder(args);

// Create the context with required extensions
var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithRegistry()
    .WithDataAnnotationValidation();

// Create and register your subject
var car = new Car(context);
builder.Services.AddSingleton(car);
builder.Services.AddSingleton(context);

var app = builder.Build();

// Map REST endpoints
app.MapSubjectWebApis<Car>("api/car");

app.Run();
```

**Required context extensions:**
- `WithFullPropertyTracking()` - Enables property change detection
- `WithRegistry()` - Enables object graph navigation and dynamic properties in JSON output

**Optional extensions:**
- `WithParents()` - Required if using `GetJsonPath()` for JSON path resolution from child to root
- `WithDataAnnotationValidation()` - Enables validation via data annotations
- `WithLifecycle()` - Enables attach/detach callbacks
- `WithHostedServices(builder.Services)` - Registers subjects implementing `BackgroundService`

This creates three endpoints:

| Method | Path | Description |
|--------|------|-------------|
| `GET` | `/api/car` | Returns the subject as JSON |
| `POST` | `/api/car` | Updates properties via JSON path |
| `GET` | `/api/car/structure` | Returns the subject structure as `SubjectUpdate` |

## Features

### GET - Read Subject State

Returns the entire subject graph as JSON, using camelCase property names:

```http
GET /api/car
```

Response:
```json
{
  "name": "My Car",
  "tires": [
    { "pressure": 2.5 },
    { "pressure": 2.4 },
    { "pressure": 2.6 },
    { "pressure": 2.5 }
  ],
  "averagePressure": 2.5
}
```

Nested subjects and collections are serialized recursively.

### POST - Update Properties

Update one or more properties using JSON paths:

```http
POST /api/car
Content-Type: application/json

{
  "name": "Updated Car",
  "tires[0].pressure": 2.8
}
```

The endpoint:
1. Resolves JSON paths to properties (see [JSON Paths](#json-paths))
2. Validates that paths exist and properties are writable
3. Runs the `IPropertyValidator` validators (see [Validation Integration](#validation-integration))
4. Applies the updates one after another

The updates are not applied atomically. Steps 1 to 3 check all updates before any is written, so a request rejected there changes nothing. A write that still fails, for example because a setter throws, leaves the updates applied before it in place.

#### JSON Paths

A path names properties in camelCase, separated by dots. A bracketed segment addresses an item of a collection or dictionary property, the same way the GET response nests them:

| Path | Addresses |
|------|-----------|
| `name` | A property of the root subject |
| `engine.power` | A property of a child subject |
| `tires[0].pressure` | A property of the collection item at the zero-based position `0` |
| `recipes[Espresso].waterAmount` | A property of the dictionary entry with the key `Espresso` |

A dictionary key is written as its invariant text without quotes, for example `slots[42]` for an integer key. Keys containing `.`, `[` or `]` cannot be addressed. A position or key that does not address an item is reported as an unknown path.

#### Error Responses

**Unknown paths:**
```json
{
  "detail": "Unknown property paths.",
  "unknownPaths": ["invalidProperty"]
}
```

**Read-only properties:**
```json
{
  "detail": "Attempted to change read only property.",
  "readOnlyPaths": ["averagePressure"]
}
```

**Validation errors:**
```json
{
  "detail": "Property updates have invalid values.",
  "errors": {
    "tires[0].pressure": ["Value must be between 0 and 10"]
  }
}
```

### GET /structure - Subject Metadata

Returns a `SubjectUpdate` with complete type information and structure:

```http
GET /api/car/structure
```

Useful for clients that need to discover the subject schema dynamically.

## API Reference

### MapSubjectWebApis

```csharp
// Use registered service (subject must be registered with exact type TSubject)
app.MapSubjectWebApis<TSubject>(string path);

// Use custom selector (for more control over subject resolution)
app.MapSubjectWebApis<TSubject>(
    Func<IServiceProvider, IInterceptorSubject> subjectSelector,
    string path);
```

**Example with custom selector:**
```csharp
// Expose a nested subject
app.MapSubjectWebApis<Tire>(
    sp => sp.GetRequiredService<Car>().Tires[0],
    "api/tire/front-left");
```

### Extension Methods

#### ToJsonObject

Converts a subject to a `JsonObject`, including both static and dynamic properties:

```csharp
var json = subject.ToJsonObject(jsonSerializerOptions);
```

Requires `WithRegistry()` for dynamic properties to be included.

#### FindPropertyFromJsonPath

Resolves a JSON path (see [JSON Paths](#json-paths)) to a property:

```csharp
var (subject, property) = rootSubject.FindPropertyFromJsonPath("tires[0].pressure");
// subject: the Tire instance at index 0
// property: the Pressure property metadata
```

Returns `(null, default)` if the path cannot be resolved.

## Validation Integration

The POST endpoint validates each incoming update with the `IPropertyValidator` services of the updated subject's context and the `IPropertyValidator` services registered in the ASP.NET Core service collection. A validator instance registered in both runs once. Invalid values are rejected with a `400 Bad Request` listing the validation errors (see [Error Responses](#error-responses)), and no update is applied. A `ValidationException` thrown while writing a value, for example by a custom write interceptor, is returned in the same format for the update that failed.

**Recommended approach** - use the context extension:
```csharp
var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithDataAnnotationValidation();  // Registers DataAnnotationsValidator
```

**Alternative** - register validators via DI:
```csharp
builder.Services.AddSingleton<IPropertyValidator, DataAnnotationsValidator>();
```

The `DataAnnotationsValidator` from `Namotion.Interceptor.Validation` validates against data annotations like `[Range]`, `[Required]`, etc.

**Example subject with validation:**
```csharp
[InterceptorSubject]
public partial class Tire
{
    [Range(0, 10)]
    public partial decimal Pressure { get; set; }
}
```

## JSON Serialization

Property names are converted using the configured `JsonSerializerOptions.PropertyNamingPolicy`. By default, ASP.NET Core uses camelCase.

Configure custom serialization:

```csharp
builder.Services.Configure<JsonOptions>(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
```

## OpenAPI Integration

Endpoints are automatically tagged with the subject type name for Swagger/OpenAPI grouping.

**Setup OpenAPI/Swagger:**
```csharp
var builder = WebApplication.CreateBuilder(args);

// Add OpenAPI services
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApiDocument();

var app = builder.Build();

// Map subject endpoints (tagged as "Car")
app.MapSubjectWebApis<Car>("api/car");

// Enable OpenAPI UI
app.UseOpenApi();
app.UseSwaggerUi();

app.Run();
```

**OpenAPI behavior:**
- All endpoints are tagged with `typeof(TSubject).Name` (e.g., "Car")
- The GET endpoint declares `.Produces<TSubject>()` so Swagger displays the subject's schema
- The POST endpoint documents `Dictionary<string, JsonElement>` as input, an empty `200` response on success and `ProblemDetails` for errors

## Complete Example

Here's a complete example based on the `Namotion.Interceptor.SampleWeb` project:

**Subject definitions:**
```csharp
[InterceptorSubject]
public partial class Car
{
    public partial string Name { get; set; }
    public partial Tire[] Tires { get; set; }

    [Derived]
    public decimal AveragePressure => Tires.Average(t => t.Pressure);

    public Car()
    {
        Tires = Enumerable.Range(1, 4).Select(_ => new Tire()).ToArray();
        Name = "My Car";
    }
}

[InterceptorSubject]
public partial class Tire
{
    public partial decimal Pressure { get; set; }
}
```

**Program.cs:**
```csharp
var builder = WebApplication.CreateBuilder(args);

// Create context with all required extensions
var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithRegistry()
    .WithParents()
    .WithLifecycle()
    .WithDataAnnotationValidation();

// Create and register subject
var car = new Car(context);
builder.Services.AddSingleton(car);
builder.Services.AddSingleton(context);

// Add OpenAPI support
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApiDocument();

var app = builder.Build();

// Expose subject via REST API
app.MapSubjectWebApis<Car>("api/car");

// Enable Swagger UI
app.UseOpenApi();
app.UseSwaggerUi();

app.Run();
```

See also: `src/Namotion.Interceptor.SampleWeb` for a working example with OPC UA, MQTT, and GraphQL integration.
