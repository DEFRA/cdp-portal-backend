using System.Text.Json.Serialization;
using Defra.Cdp.Backend.Api.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.IdGenerators;

namespace Defra.Cdp.Backend.Api.Services.TestSuites.Models;

public class FailureReason(string containerName, string reason)
{
    [property: JsonPropertyName("containerName")]
    public string ContainerName { get; init; } = containerName;

    [property: JsonPropertyName("reason")]
    public string Reason { get; init; } = reason;

    protected bool Equals(FailureReason other)
    {
        return ContainerName == other.ContainerName && Reason == other.Reason;
    }

    public override bool Equals(object? obj)
    {
        if (obj is null) return false;
        if (ReferenceEquals(this, obj)) return true;
        if (obj.GetType() != GetType()) return false;
        return Equals((FailureReason)obj);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(ContainerName, Reason);
    }
}

public sealed class TestRun
{
    [BsonId(IdGenerator = typeof(ObjectIdGenerator))]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Always)]
    public ObjectId? Id { get; init; } = default!;

    [property: JsonPropertyName("runId")]
    public string RunId { get; init; } = default!;

    [property: JsonPropertyName("testSuite")]
    public string TestSuite { get; init; } = default!;

    [property: JsonPropertyName("environment")]
    public string Environment { get; init; } = default!;

    [property: JsonPropertyName("cpu")] public int Cpu { get; init; } = default!;

    [property: JsonPropertyName("memory")] public int Memory { get; init; } = default!;

    [property: JsonPropertyName("user")]
    public UserDetails User { get; init; } = default!;

    [property: JsonPropertyName("deployment")]
    public DeploymentDetails? Deployment { get; init; } = default!;

    [property: JsonPropertyName("created")]
    public DateTime Created { get; init; } = DateTime.Now;

    [property: JsonPropertyName("taskArn")]
    public string? TaskArn { get; set; }

    [property: JsonPropertyName("taskStatus")]
    public string? TaskStatus { get; set; }

    [property: JsonPropertyName("taskLastUpdated")]
    public DateTime? TaskLastUpdate { get; set; }

    [property: JsonPropertyName("testStatus")]
    public string? TestStatus { get; set; }

    [property: JsonPropertyName("tag")]
    public string? Tag { get; set; }

    [property: JsonPropertyName("failureReasons")]
    public List<FailureReason> FailureReasons { get; set; } = [];

    [property: JsonPropertyName("configVersion")]
    public string? ConfigVersion { get; set; }

    [property: JsonPropertyName("profile")]
    public string? Profile { get; set; }
    
    [property: JsonPropertyName("snapshotUrls")]
    public List<string>? SnapshotUrls { get; set; }
}

public sealed class DeploymentDetails
{
    [property: JsonPropertyName("deploymentId")]
    public string? DeploymentId { get; init; }

    [property: JsonPropertyName("version")]
    public string? Version { get; init; }

    [property: JsonPropertyName("service")]
    public string? Service { get; init; }
}

public static class TestRunStatuses
{
    public const string TestPassed = "passed";
    public const string TestFailed = "failed";
}

public static class TestRunTaskStatus
{
    public const string Starting = "starting";
    public const string Failed = "failed";
    public const string InProgress = "in-progress";
    public const string Finished = "finished";
    public const string Stopping = "stopping";
    public const string Unknown = "unknown";
}