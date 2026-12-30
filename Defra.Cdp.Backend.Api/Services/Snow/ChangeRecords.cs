using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using static Defra.Cdp.Backend.Api.Services.Deployments.Ecs.DeploymentStatus;

namespace Defra.Cdp.Backend.Api.Services.Snow;

// The one place that decides a deployment's Change Record, including when it has failed and can be retried
public static class ChangeRecords
{
    // Null when the deployment's environment has no change requests
    public static ChangeRecord? For(Deployment deployment, SnowOptions options, DateTime now)
    {
        if (!options.Workflows.ContainsKey(deployment.Environment))
        {
            return null;
        }

        var changeRequest = deployment.ServiceNowChangeRequest;
        return changeRequest == null
            ? BeforeChangeRequest(deployment, options, now)
            : ForChangeRequest(changeRequest, deployment.Created, options, now);
    }

    public static void AddTo(Deployment deployment, SnowOptions options, DateTime now) =>
        deployment.ChangeRecord = For(deployment, options, now);

    private static ChangeRecord BeforeChangeRequest(Deployment deployment, SnowOptions options, DateTime now)
    {
        var withinReplyWindow = now - deployment.Created < options.ReplyWindow;

        if (withinReplyWindow && deployment.Status is Requested or Pending)
        {
            return State(ChangeRecordStates.RollingOut);
        }

        if (!options.AppliesTo(deployment))
        {
            return State(ChangeRecordStates.NotApplicable);
        }

        if (deployment.LastDeploymentStatus != SERVICE_DEPLOYMENT_COMPLETED)
        {
            return State(ChangeRecordStates.NotRequested);
        }

        // The request is on its way to GitHub, or nothing was recorded in time
        return withinReplyWindow ? InProgress(1, options.MaxAttempts) : State(ChangeRecordStates.Failed);
    }

    private static ChangeRecord ForChangeRequest(
        ServiceNowChangeRequest changeRequest,
        DateTime created,
        SnowOptions options,
        DateTime now)
    {
        // After a Retry the reply window counts from the new request, not from the deployment
        var sentAt = changeRequest.RequestedAt ?? created;
        var withinReplyWindow = now - sentAt < options.ReplyWindow;

        return changeRequest.Status switch
        {
            ChangeRequestStatuses.Created => new ChangeRecord
            {
                State = ChangeRecordStates.Created, ChangeRequestNumber = changeRequest.ChangeRequestNumber
            },
            ChangeRequestStatuses.Failed => State(ChangeRecordStates.Failed),
            ChangeRequestStatuses.Requested or ChangeRequestStatuses.Pending when !withinReplyWindow =>
                State(ChangeRecordStates.Failed),
            ChangeRequestStatuses.Requested => InProgress(1, options.MaxAttempts),
            // Attempt is the one that just failed, so the next one is in progress
            ChangeRequestStatuses.Pending => InProgress(
                (changeRequest.Attempt ?? 0) + 1, changeRequest.MaxAttempts ?? options.MaxAttempts),
            _ => State(ChangeRecordStates.NotRequested)
        };
    }

    private static ChangeRecord State(string state) => new() { State = state };

    private static ChangeRecord InProgress(int attempt, int maxAttempts) => new()
    {
        State = ChangeRecordStates.InProgress, Attempt = attempt, MaxAttempts = maxAttempts
    };
}
