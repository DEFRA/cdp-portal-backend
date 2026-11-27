using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.Tests.Services.GithubWorkflowEvents.Services;

public class ServiceNowChangeRequestHandlerTests
{
    private readonly IDeploymentsService _deploymentsService = Substitute.For<IDeploymentsService>();

    private ServiceNowChangeRequestHandler CreateHandler() => new(_deploymentsService, NullLoggerFactory.Instance);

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
}
