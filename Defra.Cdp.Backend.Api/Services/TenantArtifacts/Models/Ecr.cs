using System.Text.Json.Serialization;

namespace Defra.Cdp.Backend.Api.Services.TenantArtifacts.Models;


public record SqsEcrEventDetail(
    [property: JsonPropertyName("result")] string Result,
    [property: JsonPropertyName("repository-name")]
    string RepositoryName,
    [property: JsonPropertyName("image-tag")]
    string ImageTag,
    [property: JsonPropertyName("action-type")]
    string ActionType,
    [property: JsonPropertyName("image-digest")]
    string ImageDigest
);

public sealed record SqsEcrEvent(
    [property: JsonPropertyName("detail")] SqsEcrEventDetail Detail,
    [property: JsonPropertyName("detail-type")]
    string DetailType
);

public sealed record EcrEventCopy(string MessageId, DateTimeOffset? CreatedAt, string Body);
