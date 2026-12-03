using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Snow;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.Cdp.Backend.Api.Endpoints;

public static class ServiceNowEndpoint
{
    public static void MapServiceNowEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/servicenow/status", GetStatus);
    }

    // GET /servicenow/status?environment=prod
    private static async Task<Ok<ServiceNowState>> GetStatus(
        IIntegrationOutcomesService integrationOutcomesService,
        [FromQuery] string environment,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var failures = await integrationOutcomesService.FailuresSinceLastSuccess(
            ServiceNowStatus.Integration,
            environment,
            now - ServiceNowStatus.Lookback,
            cancellationToken);
        return TypedResults.Ok(ServiceNowStatus.Evaluate(failures, now));
    }
}
