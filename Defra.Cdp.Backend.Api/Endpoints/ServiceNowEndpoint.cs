using Defra.Cdp.Backend.Api.Services.FeatureToggles;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Snow;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.Cdp.Backend.Api.Endpoints;

public static class ServiceNowEndpoint
{
    public static void MapServiceNowEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/servicenow/notice", GetNotice);
    }

    // GET /servicenow/notice?environment=prod
    private static async Task<Ok<ServiceNowNotice>> GetNotice(
        IFeatureTogglesService featureTogglesService,
        IIntegrationOutcomesService integrationOutcomesService,
        [FromQuery] string environment,
        CancellationToken cancellationToken)
    {
        var toggles = await featureTogglesService.GetAllToggles(cancellationToken);
        bool IsOn(string id) => toggles.Exists(toggle => toggle.Id == id && toggle.Active);

        if (IsOn(ServiceNowStatus.ManualToggleId))
        {
            return TypedResults.Ok(new ServiceNowNotice(Show: true));
        }

        if (!IsOn(ServiceNowStatus.AutoDetectionToggleId))
        {
            return TypedResults.Ok(new ServiceNowNotice(Show: false));
        }

        var health = await HealthOf(integrationOutcomesService, environment, cancellationToken);
        return TypedResults.Ok(new ServiceNowNotice(Show: health == ServiceNowHealth.Down));
    }

    private static async Task<ServiceNowHealth> HealthOf(
        IIntegrationOutcomesService integrationOutcomesService,
        string environment,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var failures = await integrationOutcomesService.FailuresSinceLastSuccess(
            ServiceNowStatus.Integration,
            environment,
            now - ServiceNowStatus.Lookback,
            cancellationToken);
        return ServiceNowStatus.Evaluate(failures, now);
    }
}
