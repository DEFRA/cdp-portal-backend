using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Snow;
using Defra.Cdp.Backend.Api.Services.Snow.Models;

namespace Defra.Cdp.Backend.Api.Tests.Services.Snow;

public class ChangeRecordsTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime GoLive = new(2026, 10, 23, 0, 0, 0, DateTimeKind.Utc);

    private static readonly SnowOptions Options = new()
    {
        Workflows = { ["prod"] = "deploy.yml" },
        ChangeRequestsFrom = { ["prod"] = GoLive }
    };

    private static Deployment CompletedDeployment(
        ServiceNowChangeRequest? changeRequest = null,
        DateTime? created = null,
        string status = "running",
        string? lastDeploymentStatus = "SERVICE_DEPLOYMENT_COMPLETED",
        string environment = "prod") => new()
    {
        CdpDeploymentId = "deployment-123",
        Environment = environment,
        Service = "cdp-portal-backend",
        Created = created ?? Now.AddHours(-1),
        Status = status,
        LastDeploymentStatus = lastDeploymentStatus,
        ServiceNowChangeRequest = changeRequest
    };

    private static ServiceNowChangeRequest ChangeRequest(
        string status,
        int? attempt = null,
        int? maxAttempts = null,
        DateTime? requestedAt = null,
        string? changeRequestNumber = null) => new()
    {
        Status = status,
        CdpDeploymentId = "deployment-123",
        Service = "cdp-portal-backend",
        Attempt = attempt,
        MaxAttempts = maxAttempts,
        RequestedAt = requestedAt,
        ChangeRequestNumber = changeRequestNumber
    };

    [Fact]
    public void ShowsTheChgNumberOnceCreated()
    {
        var changeRecord = ChangeRecords.For(
            CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Created, changeRequestNumber: "CHG0012345")),
            Options, Now);

        Assert.Equal(ChangeRecordStates.Created, changeRecord?.State);
        Assert.Equal("CHG0012345", changeRecord?.ChangeRequestNumber);
        Assert.False(changeRecord?.Retryable);
    }

    [Fact]
    public void ShowsAttemptOneOfThreeBeforeAnyReply()
    {
        var changeRecord = ChangeRecords.For(
            CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested)), Options, Now);

        Assert.Equal(1, changeRecord?.Attempt);
        Assert.Equal(3, changeRecord?.MaxAttempts);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    public void ShowsTheNextAttemptWhileRetrying(int failedAttempt, int attemptInProgress)
    {
        var changeRecord = ChangeRecords.For(
            CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Pending, attempt: failedAttempt, maxAttempts: 3)),
            Options, Now);

        Assert.Equal(ChangeRecordStates.InProgress, changeRecord?.State);
        Assert.Equal(attemptInProgress, changeRecord?.Attempt);
        Assert.Equal(3, changeRecord?.MaxAttempts);
    }

    public static TheoryData<string, Deployment, string> States => new()
    {
        { "still rolling out", CompletedDeployment(status: "pending", lastDeploymentStatus: null), ChangeRecordStates.RollingOut },
        { "first attempt runs", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested)), ChangeRecordStates.InProgress },
        { "first request to GitHub on its way", CompletedDeployment(), ChangeRecordStates.InProgress },
        { "every attempt failed", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)), ChangeRecordStates.Failed },
        { "sent, no reply in time", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested), Now.AddHours(-26)), ChangeRecordStates.Failed },
        { "attempt failed, then no reply in time", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Pending, 1, 3), Now.AddHours(-26)), ChangeRecordStates.Failed },
        { "nothing recorded in time", CompletedDeployment(created: Now.AddHours(-26)), ChangeRecordStates.Failed },
        { "window counts from the latest request after a Retry", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested, requestedAt: Now.AddMinutes(-1)), Now.AddDays(-3)), ChangeRecordStates.InProgress },
        { "deployment itself failed", CompletedDeployment(status: "failed", lastDeploymentStatus: "SERVICE_DEPLOYMENT_FAILED"), ChangeRecordStates.NotRequested },
        { "deployed before go-live", CompletedDeployment(created: GoLive.AddDays(-1)), ChangeRecordStates.NotApplicable }
    };

    [Theory]
    [MemberData(nameof(States))]
    public void WorksOutTheState(string reason, Deployment deployment, string expected)
    {
        var changeRecord = ChangeRecords.For(deployment, Options, Now);

        Assert.True(changeRecord?.State == expected, $"{reason}: got {changeRecord?.State}");
        Assert.Equal(expected == ChangeRecordStates.Failed, changeRecord?.Retryable);
    }

    [Fact]
    public void NoChangeRecordWhereThereAreNoChangeRequests()
    {
        Assert.Null(ChangeRecords.For(CompletedDeployment(environment: "dev"), Options, Now));
    }
}
