using Defra.Cdp.Backend.Api.Models;

namespace Defra.Cdp.Backend.Api.Config;

public class SnowOptions
{
    public const string Prefix = "Snow";

    public Dictionary<string, string> Workflows { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    // When change requests went live per environment. Older deployments never had one and can't be retried.
    // Keep in step with changeRequestsFrom in cdp-portal-frontend.
    public Dictionary<string, DateTime> ChangeRequestsFrom { get; init; } =
        new(StringComparer.OrdinalIgnoreCase);

    // How long a request may go without a reply before it counts as failed.
    // Keep in step with CHANGE_REQUEST_RECENT_WINDOW_MS in cdp-portal-frontend.
    public TimeSpan ReplyWindow { get; init; } = TimeSpan.FromHours(24);

    public bool AppliesTo(Deployment deployment) =>
        Workflows.ContainsKey(deployment.Environment) &&
        ChangeRequestsFrom.TryGetValue(deployment.Environment, out var from) &&
        deployment.Created >= from;
}
