using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Integrations.Models;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.Tests.Services.GithubWorkflowEvents.Services;

public class ServiceNowChangeRequestHandlerTests
{
    private readonly IDeploymentsService _deploymentsService = Substitute.For<IDeploymentsService>();
    private readonly IIntegrationOutcomesService _outcomes = Substitute.For<IIntegrationOutcomesService>();

    private ServiceNowChangeRequestHandler CreateHandler() =>
        new(_deploymentsService, _outcomes, NullLoggerFactory.Instance);

    private void DeploymentExists()
    {
        _deploymentsService.UpdateServiceNowChangeRequest(Arg.Any<ServiceNowChangeRequest>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _deploymentsService.FindDeployment("deployment-123", Arg.Any<CancellationToken>())
            .Returns(new Deployment { CdpDeploymentId = "deployment-123", Environment = "prod", Service = "tenant-backend" });
    }

    private const string FailedAtCreationEvent =
        """
        {
          "eventType": "servicenow-change-request",
          "timestamp": "2026-11-27T15:00:00Z",
          "payload": {
            "status": "pending",
            "cdpDeploymentId": "deployment-123",
            "service": "tenant-backend",
            "workflowRunUrl": "https://github.com/DEFRA/cdp-deployments-snow/actions/runs/1",
            "failureStage": "change_creation",
            "attempt": 1,
            "maxAttempts": 3
          }
        }
        """;

    private static string CreatedEvent(string changeRequestNumber) =>
        $$"""
          {
            "eventType": "servicenow-change-request",
            "timestamp": "2026-11-27T15:00:00Z",
            "payload": {
              "status": "created",
              "cdpDeploymentId": "deployment-123",
              "service": "tenant-backend",
              "workflowRunUrl": "https://github.com/DEFRA/cdp-deployments-snow/actions/runs/1"
              {{changeRequestNumber}}
            }
          }
          """;

    [Fact]
    public async Task Should_record_created_change_request_with_its_number()
    {
        _deploymentsService.UpdateServiceNowChangeRequest(Arg.Any<ServiceNowChangeRequest>(), Arg.Any<CancellationToken>())
            .Returns(true);

        await CreateHandler().Handle(CreatedEvent(""", "changeRequestNumber": "CHG0012345" """),
            TestContext.Current.CancellationToken);

        await _deploymentsService.Received(1).UpdateServiceNowChangeRequest(
            Arg.Is<ServiceNowChangeRequest>(cr =>
                cr.Status == "created" && cr.ChangeRequestNumber == "CHG0012345" &&
                cr.CdpDeploymentId == "deployment-123"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ignore_created_event_without_a_change_request_number()
    {
        await CreateHandler().Handle(CreatedEvent(""), TestContext.Current.CancellationToken);

        await _deploymentsService.DidNotReceive().UpdateServiceNowChangeRequest(
            Arg.Any<ServiceNowChangeRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_ignore_pending_event_without_attempt_counts()
    {
        var msg = """
                  {
                    "eventType": "servicenow-change-request",
                    "timestamp": "2026-11-27T15:00:00Z",
                    "payload": {
                      "status": "pending",
                      "cdpDeploymentId": "deployment-123",
                      "service": "tenant-backend",
                      "workflowRunUrl": "https://github.com/DEFRA/cdp-deployments-snow/actions/runs/1",
                      "attempt": 2
                    }
                  }
                  """;

        await CreateHandler().Handle(msg, TestContext.Current.CancellationToken);

        await _deploymentsService.DidNotReceive().UpdateServiceNowChangeRequest(
            Arg.Any<ServiceNowChangeRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_record_a_created_change_request_as_a_ServiceNow_success()
    {
        DeploymentExists();

        await CreateHandler().Handle(CreatedEvent(""", "changeRequestNumber": "CHG0012345" """),
            TestContext.Current.CancellationToken);

        await _outcomes.Received(1).Record(
            Arg.Is<IntegrationOutcome>(o =>
                o.Integration == "servicenow" && o.Outcome == IntegrationOutcomeKinds.Success &&
                o.Subject == "tenant-backend" && o.Environment == "prod"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_record_a_failed_attempt_as_a_ServiceNow_failure()
    {
        DeploymentExists();

        await CreateHandler().Handle(FailedAtCreationEvent, TestContext.Current.CancellationToken);

        await _outcomes.Received(1).Record(
            Arg.Is<IntegrationOutcome>(o =>
                o.Outcome == IntegrationOutcomeKinds.Failure &&
                o.At == new DateTime(2026, 11, 27, 15, 0, 0, DateTimeKind.Utc) &&
                o.Environment == "prod"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Should_record_nothing_for_an_unknown_deployment()
    {
        await CreateHandler().Handle(FailedAtCreationEvent, TestContext.Current.CancellationToken);

        await _outcomes.DidNotReceiveWithAnyArgs().Record(default!, default);
    }

    [Fact]
    public async Task Should_not_record_a_failure_from_before_ServiceNow_was_called()
    {
        DeploymentExists();

        await CreateHandler().Handle(
            FailedAtCreationEvent.Replace("\"change_creation\"", "\"unknown\""),
            TestContext.Current.CancellationToken);

        await _outcomes.DidNotReceiveWithAnyArgs().Record(default!, default);
    }
}
