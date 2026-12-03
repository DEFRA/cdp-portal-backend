using Defra.Cdp.Backend.Api.Models;

namespace Defra.Cdp.Backend.Api.Services.Snow;

public record ServiceNowState(string Status, DateTime? Since);

public static class ServiceNowStatus
{
    public const string Integration = "servicenow";
    public const string Operation = "change-request";

    public static readonly TimeSpan Lookback = TimeSpan.FromHours(6);
    public const int MinFailures = 3;
    public const int MinDeployments = 2;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);

    public const string Up = "up";
    public const string Down = "down";
    public const string Unknown = "unknown";

    public static ServiceNowState Evaluate(IReadOnlyList<IntegrationOutcome> failures, DateTime now)
    {
        var deployments = failures.Select(f => f.Subject).Distinct().Count();
        if (failures.Count < MinFailures || deployments < MinDeployments)
        {
            return new ServiceNowState(Up, null);
        }

        var since = failures.Min(f => f.At);
        var newest = failures.Max(f => f.At);
        return now - newest > StaleAfter
            ? new ServiceNowState(Unknown, since)
            : new ServiceNowState(Down, since);
    }
}
