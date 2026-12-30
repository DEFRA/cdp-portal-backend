using System.Text.Json;
using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Github.Workflows;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using Microsoft.Extensions.Options;
using Serilog.Context;
using static Defra.Cdp.Backend.Api.Services.Deployments.Ecs.DeploymentStatus;

namespace Defra.Cdp.Backend.Api.Services.Snow;

public interface ISnowDeploymentTriggerService
{
    Task TriggerDeploymentRecord(ServiceStatusChange statusChange, CancellationToken cancellationToken);

    /// <summary>
    /// Sends the change request again, as a new run with its own automatic attempts, for a deployment whose request
    /// failed, got no reply in time, or never reached GitHub.
    /// </summary>
    Task<SnowRetryResult> RetryDeploymentRecord(
        string service,
        string deploymentId,
        CancellationToken cancellationToken);
}

/// <summary>
/// The request to GitHub to start the change request workflow failed. Thrown only around that call, so callers can
/// tell a GitHub failure from other errors.
/// </summary>
public class SnowDispatchException(Exception inner)
    : Exception("Failed to start the ServiceNow change request workflow on GitHub", inner);

public enum SnowRetryResult
{
    Requested,
    NotFound,

    // Someone got there first: a change request exists, or a request is already in progress (e.g. retried from
    // another tab, or by someone else at the same moment). The UI hides Retry then, so this comes from a page that is
    // out of date.
    AlreadyHandled,

    // Retry doesn't apply: no change requests in this environment, deployed before they went live, or the deployment
    // itself didn't complete
    NotRetryable,
    DispatchFailed
}

public class SnowDeploymentTriggerService(
    ITriggerWorkflowService triggerWorkflowService,
    IEntitiesService entitiesService,
    IDeploymentsService deploymentsService,    
    IOptions<SnowOptions> snowOptions,
    ILogger<SnowDeploymentTriggerService> logger) : ISnowDeploymentTriggerService
{
    private const string Repo = "cdp-deployments-snow";
    private const string SnowWorkflowTriggerEventAction = "snow-deployment-record-triggered";
    private const string DispatchFailureStage = "dispatch";

    public async Task<SnowRetryResult> RetryDeploymentRecord(
        string service,
        string deploymentId,
        CancellationToken cancellationToken)
    {
        var deployment = await deploymentsService.FindDeployment(deploymentId, cancellationToken);
        if (deployment == null || !string.Equals(deployment.Service, service, StringComparison.OrdinalIgnoreCase))
        {
            return SnowRetryResult.NotFound;
        }

        var refusal = WhyNotRetryable(deployment);
        if (refusal != null)
        {
            return refusal.Value;
        }

        // Unlike the first request, Retry stores requested before calling GitHub: only the click that wins the claim
        // goes on, so two people (or tabs) retrying at once start one run, not two
        if (!await deploymentsService.ClaimServiceNowChangeRequestRetry(deployment, DateTime.UtcNow, cancellationToken))
        {
            return SnowRetryResult.AlreadyHandled;
        }

        try
        {
            await TriggerDeploymentRecord(new ServiceStatusChange
            {
                DeploymentId = deployment.CdpDeploymentId,
                Environment = deployment.Environment,
                EntityId = deployment.Service,
                Version = deployment.Version,
                PreviousVersion = deployment.PreviousVersion,
                UserDisplayName = deployment.User?.DisplayName,
                NewStatus = SERVICE_DEPLOYMENT_COMPLETED,
                OldStatus = SERVICE_DEPLOYMENT_COMPLETED
            }, cancellationToken);
            return SnowRetryResult.Requested;
        }
        catch (SnowDispatchException ex)
        {
            logger.LogError(ex, "Failed to retry SNOW workflow for deployment {DeploymentId}", deploymentId);
            return SnowRetryResult.DispatchFailed;
        }
    }

    // Null when it can be retried, which is when the portal shows Failed
    private SnowRetryResult? WhyNotRetryable(Deployment deployment) =>
        ChangeRecords.For(deployment, snowOptions.Value, DateTime.UtcNow)?.State switch
        {
            ChangeRecordStates.Failed => null,
            ChangeRecordStates.Created or ChangeRecordStates.InProgress => SnowRetryResult.AlreadyHandled,
            _ => SnowRetryResult.NotRetryable
        };

    public async Task TriggerDeploymentRecord(ServiceStatusChange statusChange, CancellationToken cancellationToken)
    {
        if (!snowOptions.Value.Workflows.TryGetValue(statusChange.Environment, out var workflow))
        {
            return;
        }

        var entity = await entitiesService.GetEntity(statusChange.EntityId, cancellationToken);

        // Decided: for services with multiple owning teams, just report the first one (by team ID) to ServiceNow.
        var teamName = entity?.Teams
            .OrderBy(team => team.TeamId, StringComparer.OrdinalIgnoreCase)
            .Select(team => string.IsNullOrWhiteSpace(team.Name) ? team.TeamId : team.Name)
            .FirstOrDefault()
            ?? SnowPayloadDefaults.Unknown;

        var portalPayload = new SnowPortalPayload
        {
            Service = statusChange.EntityId,
            Version = statusChange.Version,
            Environment = statusChange.Environment,
            LastDeploymentStatus = statusChange.NewStatus,
            CdpDeploymentId = statusChange.DeploymentId,
            Updated = DateTime.UtcNow,
            User = string.IsNullOrWhiteSpace(statusChange.UserDisplayName)
                ? null
                : new SnowPortalUserPayload { DisplayName = statusChange.UserDisplayName }
        };

        var extendedPayload = new SnowExtendedPayload
        {
            TeamName = teamName,
            PreviousVersion = statusChange.PreviousVersion
        };

        var inputs = new SnowDeploymentWorkflowInputs(
            JsonSerializer.Serialize(portalPayload),
            JsonSerializer.Serialize(extendedPayload)
        );

        using (LogContext.PushProperty("event.action", SnowWorkflowTriggerEventAction))
        {
            
            logger.LogInformation(
                "Triggering SNOW deployment record for {Service} {Version} in {Environment}, deployment {DeploymentId}, team {TeamName}",
                statusChange.EntityId,
                statusChange.Version,
                statusChange.Environment,
                statusChange.DeploymentId,
                teamName);

            GitHubTriggerWorkflowResponse? response;
            try
            {
                response = await triggerWorkflowService.TriggerWorkflow(Repo, workflow, inputs, cancellationToken);
            }
            catch (Exception ex)
            {
                // No run exists, so the scheduled retrier in cdp-deployments-snow will never see it. Record the
                // failure so the portal shows Failed.
                await deploymentsService.UpdateServiceNowChangeRequest(
                    new ServiceNowChangeRequest
                    {
                        CdpDeploymentId = statusChange.DeploymentId,
                        Service = statusChange.EntityId,
                        Status = ChangeRequestStatuses.Failed,
                        FailureStage = DispatchFailureStage,
                        FailureReason = ex.Message,
                        RequestedAt = DateTime.UtcNow
                    }, cancellationToken);
                throw new SnowDispatchException(ex);
            }

            // Only once GitHub has accepted the run, so "requested" means a run exists
            await deploymentsService.UpdateServiceNowChangeRequest(
                new ServiceNowChangeRequest
                {
                    CdpDeploymentId = statusChange.DeploymentId,
                    Service = statusChange.EntityId,
                    Status = ChangeRequestStatuses.Requested,
                    WorkflowRunUrl = response?.WorkflowRunUrl,
                    RequestedAt = DateTime.UtcNow
                }, cancellationToken);

            logger.LogInformation(
                "Triggered SNOW workflow for deployment {DeploymentId}: response body present {HasWorkflowResponse}, run id {WorkflowRunId}, run url {WorkflowRunUrl}",
                statusChange.DeploymentId,
                response != null,
                response?.WorkflowRunId,
                response?.WorkflowRunUrl);
        }
    }
}