using Defra.Cdp.Backend.Api.Services.Integrations.Models;

namespace Defra.Cdp.Backend.Api.Services.Snow;

public enum ServiceNowHealth
{
    Up,
    Down,
    Unknown
}

public record ServiceNowNotice(bool Show);

public static class ServiceNowStatus
{
    public const string Integration = "servicenow";

    public const string ManualToggleId = "servicenow-down";
    public const string AutoDetectionToggleId = "servicenow-auto-detection";
    public const string RefusedStage = "change_creation";

    public static readonly TimeSpan Lookback = TimeSpan.FromHours(6);
    public const int MinFailures = 3;
    public const int MinServices = 2;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);

    public static ServiceNowHealth Evaluate(IReadOnlyList<IntegrationOutcome> failures, DateTime now)
    {
        var services = failures.Select(f => f.Subject).Distinct().Count();
        if (failures.Count < MinFailures || services < MinServices)
        {
            return ServiceNowHealth.Up;
        }

        var newest = failures.Max(f => f.At);
        return now - newest > StaleAfter ? ServiceNowHealth.Unknown : ServiceNowHealth.Down;
    }
}
