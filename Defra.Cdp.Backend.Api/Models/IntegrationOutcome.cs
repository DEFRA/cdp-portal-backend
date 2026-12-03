using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.IdGenerators;

namespace Defra.Cdp.Backend.Api.Models;

public class IntegrationOutcome
{
    [BsonId(IdGenerator = typeof(ObjectIdGenerator))]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Always)]
    public ObjectId? Id { get; init; }

    public required string Integration { get; init; }
    public required string Operation { get; init; }
    public required string Outcome { get; init; }

    // What the call was for, e.g. a deployment ID, so failures can be counted per subject
    public required string Subject { get; init; }

    public required string Environment { get; init; }
    public DateTime At { get; init; }
}

public static class IntegrationOutcomeKinds
{
    public const string Success = "success";
    public const string Failure = "failure";
}
