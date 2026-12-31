using System.Text.Json.Serialization;

namespace HomeBlaze.Authentication.Components.Accounts;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AccountRedirect))]
[JsonSerializable(typeof(AccountErrors))]
internal sealed partial class AccountJsonContext : JsonSerializerContext;
