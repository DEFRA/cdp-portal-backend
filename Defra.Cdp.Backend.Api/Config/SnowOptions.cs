using Defra.Cdp.Backend.Api.Services.Deployments.Models;


namespace Defra.Cdp.Backend.Api.Config;

public class SnowOptions
{
    public const string Prefix = "Snow";

    public Dictionary<string, string> Workflows { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    // When change requests went live per environment. Older deployments never had one and can't be retried.
    public Dictionary<string, DateTimeOffset> ChangeRequestsFrom { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    // How long a request may go without a reply before it counts as failed.
    public TimeSpan ReplyWindow { get; init; } = TimeSpan.FromHours(24);

    // Must match cdp-deployments-snow's SNOW_RETRY_MAX_ATTEMPTS; the first attempt's events don't carry it.
    public int MaxAttempts { get; init; } = 3;

    public bool AppliesTo(Deployment deployment) =>
        Workflows.ContainsKey(deployment.Environment) &&
        ChangeRequestsFrom.TryGetValue(deployment.Environment, out var from) &&
        deployment.Created >= from;
}
