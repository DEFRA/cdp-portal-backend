using System.Text.Json.Serialization;

namespace Defra.Cdp.Backend.Api.Models;

public sealed class UserDetails
{
    [property: JsonPropertyName("id")] public string Id { get; init; } = default!;

    [property: JsonPropertyName("displayName")]
    public string DisplayName { get; init; } = default!;
}
