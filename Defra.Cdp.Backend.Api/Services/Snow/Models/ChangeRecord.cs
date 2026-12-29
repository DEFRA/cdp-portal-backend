using System.Text.Json.Serialization;

namespace Defra.Cdp.Backend.Api.Services.Snow.Models;

// What the portal shows in a deployment's Change Record. Worked out when the deployment is read, not stored.
public class ChangeRecord
{
    [JsonPropertyName("state")]
    public required string State { get; init; }

    // The attempt in progress, when State is inProgress
    [JsonPropertyName("attempt")]
    public int? Attempt { get; init; }

    [JsonPropertyName("maxAttempts")]
    public int? MaxAttempts { get; init; }

    [JsonPropertyName("changeRequestNumber")]
    public string? ChangeRequestNumber { get; init; }

    // No more automatic attempts are coming, so the tenant can retry by hand
    [JsonPropertyName("retryable")]
    public bool Retryable => State == ChangeRecordStates.Failed;
}

public static class ChangeRecordStates
{
    // The deployment is still rolling out
    public const string RollingOut = "rollingOut";

    // Deployed before change requests went live
    public const string NotApplicable = "notApplicable";

    // The deployment itself failed, so no change request is sent
    public const string NotRequested = "notRequested";

    public const string InProgress = "inProgress";
    public const string Created = "created";

    // Every automatic attempt failed, or no reply came in time
    public const string Failed = "failed";
}
