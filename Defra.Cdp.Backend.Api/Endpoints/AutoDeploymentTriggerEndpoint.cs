using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers.Models;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Defra.Cdp.Backend.Api.Endpoints;

public static class AutoDeploymentTriggerEndpoint
{
    public static void MapAutoDeploymentTriggerEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("auto-deployments", FindAll);
        app.MapGet("auto-deployments/{serviceName}", FindForServiceName);
        app.MapPost("auto-deployments", Save);
    }

    private static async Task<Results<NotFound, Ok<AutoDeploymentTrigger>>> FindForServiceName(
        [FromServices] IAutoDeploymentTriggerService autoDeploymentTriggerService, string serviceName,
        CancellationToken cancellationToken)
    {
        var result = await autoDeploymentTriggerService.FindForService(serviceName, cancellationToken);
        return result == null ? TypedResults.NotFound() : TypedResults.Ok(result);
    }

    private static async Task<Ok<List<AutoDeploymentTrigger>>> FindAll(
        [FromServices] IAutoDeploymentTriggerService autoDeploymentTriggerService, CancellationToken cancellationToken)
    {
        return TypedResults.Ok(await autoDeploymentTriggerService.FindAll(cancellationToken));
    }

    private static async Task<Results<Accepted, Created<AutoDeploymentTrigger>>> Save([FromServices] IAutoDeploymentTriggerService autoDeploymentTriggerService,
        AutoDeploymentTrigger trigger, CancellationToken cancellationToken)
    {
        var persistedTrigger = await autoDeploymentTriggerService.PersistTrigger(trigger, cancellationToken);
        return persistedTrigger == null
            ? TypedResults.Accepted("auto-deployments")
            : TypedResults.Created($"auto-deployments/{persistedTrigger.ServiceName}", persistedTrigger);
    }
}
