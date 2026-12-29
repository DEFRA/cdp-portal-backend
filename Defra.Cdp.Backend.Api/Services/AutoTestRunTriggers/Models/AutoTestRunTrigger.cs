using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.IdGenerators;

namespace Defra.Cdp.Backend.Api.Services.AutoTestRunTriggers.Models;

public record AutoTestRunTrigger
{
    [BsonId(IdGenerator = typeof(ObjectIdGenerator))]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Always)]
    public ObjectId? Id { get; init; }

    public DateTime Created { get; init; } = DateTime.Now;

    [property: JsonPropertyName("serviceName")]
    public string ServiceName { get; init; } = null!;

    [property: JsonPropertyName("testSuites")]
    public Dictionary<string, List<TestSuiteRunConfig>> TestSuites { get; init; } = [];
}

public record TestSuiteRunConfig
{
    public string? Profile { get; init; }
    public List<string> Environments { get; init; } = [];
}