using System.Text.Json;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Snow;

namespace Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;

public interface IServiceNowChangeRequestService : IGithubWorkflowEventHandler;

public class ServiceNowChangeRequestHandler(
    IDeploymentsService deploymentsService,
    IIntegrationOutcomesService integrationOutcomesService,
    ILoggerFactory loggerFactory)
    : IServiceNowChangeRequestService
{
    private readonly ILogger _logger =
        loggerFactory.CreateLogger<ServiceNowChangeRequestHandler>();

    public string EventType => "servicenow-change-request";

    public async Task Handle(string message, CancellationToken cancellationToken)
    {
        var workflowEvent = JsonSerializer.Deserialize<CommonEvent<ServiceNowChangeRequestPayload>>(message);
        if (workflowEvent == null)
        {
            _logger.LogWarning("Failed to parse Github workflow event - message: {MessageBody}", message);
            return;
        }

        var payload = workflowEvent.Payload;

        // cdp-deployments-snow only reports "created" once ServiceNow returned a CHG number
        if (payload.Status == ChangeRequestStatuses.Created && string.IsNullOrWhiteSpace(payload.ChangeRequestNumber))
        {
            _logger.LogError(
                "Ignoring ServiceNow change request event for deployment {CdpDeploymentId}: status created without a change request number",
                payload.CdpDeploymentId);
            return;
        }

        // ...and every "pending" with the attempt that failed and how many attempts there are
        if (payload.Status == ChangeRequestStatuses.Pending && (payload.Attempt is null || payload.MaxAttempts is null))
        {
            _logger.LogError(
                "Ignoring ServiceNow change request event for deployment {CdpDeploymentId}: status pending without attempt or maxAttempts",
                payload.CdpDeploymentId);
            return;
        }

        var changeRequest = new ServiceNowChangeRequest
        {
            Status = payload.Status,
            CdpDeploymentId = payload.CdpDeploymentId,
            Service = payload.Service,
            WorkflowRunUrl = payload.WorkflowRunUrl,
            ChangeRequestNumber = payload.ChangeRequestNumber,
            FailureStage = payload.FailureStage,
            FailureReason = payload.FailureReason,
            Attempt = payload.Attempt,
            MaxAttempts = payload.MaxAttempts
        };

        var updated = await deploymentsService.UpdateServiceNowChangeRequest(changeRequest, cancellationToken);

        if (!updated)
        {
            _logger.LogWarning(
                "Deployment {CdpDeploymentId} not found for ServiceNow change request",
                changeRequest.CdpDeploymentId);
            return;
        }

        await RecordOutcome(payload, workflowEvent.Timestamp, cancellationToken);
    }

    // Every attempt's result, so the portal can tell when ServiceNow itself is down
    private async Task RecordOutcome(
        ServiceNowChangeRequestPayload payload,
        DateTime at,
        CancellationToken cancellationToken)
    {
        var succeeded = payload.Status == ChangeRequestStatuses.Created;

        // A run that broke before calling ServiceNow (checkout, secrets) reports stage "unknown": not ServiceNow's fault
        if (!succeeded && payload.FailureStage != ServiceNowStatus.RefusedStage)
        {
            return;
        }

        var deployment = await deploymentsService.FindDeployment(payload.CdpDeploymentId, cancellationToken);
        if (deployment == null)
        {
            return;
        }

        await integrationOutcomesService.Record(new IntegrationOutcome
        {
            Integration = ServiceNowStatus.Integration,
            Outcome = succeeded ? IntegrationOutcomeKinds.Success : IntegrationOutcomeKinds.Failure,
            Subject = payload.Service,
            Environment = deployment.Environment,
            At = at
        }, cancellationToken);
    }
}