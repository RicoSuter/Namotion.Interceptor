using System.Text.Json.Serialization;

namespace HomeBlaze.Authentication.Blazor;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AccountRedirect))]
[JsonSerializable(typeof(AccountErrors))]
internal sealed partial class AccountJsonContext : JsonSerializerContext;
