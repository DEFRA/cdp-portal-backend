using System.Text.Json;
using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.Github.Workflows;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Snow;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using EntityStatus = Defra.Cdp.Backend.Api.Services.Entities.Model.Status;
using EntityType = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

namespace Defra.Cdp.Backend.Api.Tests.Services.Snow;

public class SnowDeploymentTriggerServiceTests
{
    [Fact]
    public async Task TriggersWorkflowWithStringifiedPayloads()
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var entitiesService = Substitute.For<IEntitiesService>();
        var deploymentService = Substitute.For<IDeploymentsService>();

        entitiesService.GetEntity("cdp-portal-backend", Arg.Any<CancellationToken>())
            .Returns(new Entity
            {
                Name = "cdp-portal-backend",
                Type = EntityType.Microservice,
                Status = EntityStatus.Created,
                Teams =
                [
                    new Team { TeamId = "zebra", Name = "Zebra Team" },
                    new Team { TeamId = "alpha", Name = "Alpha Team" }
                ]
            });
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse { WorkflowRunId = 12345 });

        var service = new SnowDeploymentTriggerService(triggerWorkflowService, entitiesService, deploymentService,
            Options.Create(new SnowOptions { Workflows = new Dictionary<string, string> { ["prod"] = "deploy.yml" } }),
            NullLogger<SnowDeploymentTriggerService>.Instance);
        var statusChange = new ServiceStatusChange
        {
            DeploymentId = "deployment-123",
            Environment = "prod",
            OldStatus = "SERVICE_DEPLOYMENT_IN_PROGRESS",
            NewStatus = "SERVICE_DEPLOYMENT_COMPLETED",
            EntityId = "cdp-portal-backend",
            Version = "1.2.3",
            PreviousVersion = "1.2.2",
            UserDisplayName = "Portal User"
        };

        await service.TriggerDeploymentRecord(statusChange, TestContext.Current.CancellationToken);

        await triggerWorkflowService.Received(1).TriggerWorkflow(
            "cdp-deployments-snow",
            "deploy.yml",
            Arg.Any<SnowDeploymentWorkflowInputs>(),
            Arg.Any<CancellationToken>());

        var call = triggerWorkflowService.ReceivedCalls().Single();
        var inputs = Assert.IsType<SnowDeploymentWorkflowInputs>(call.GetArguments()[2]);
        Assert.NotNull(inputs.ExtendedPayload);
        var portalPayload = JsonSerializer.Deserialize<SnowPortalPayload>(inputs.PortalPayload);
        var extendedPayload = JsonSerializer.Deserialize<SnowExtendedPayload>(inputs.ExtendedPayload!);

        Assert.NotNull(portalPayload);
        Assert.NotNull(extendedPayload);
        Assert.Equal("cdp-portal-backend", portalPayload.Service);
        Assert.Equal("deployment-123", portalPayload.CdpDeploymentId);
        Assert.Equal("SERVICE_DEPLOYMENT_COMPLETED", portalPayload.LastDeploymentStatus);
        Assert.NotNull(portalPayload.User);
        Assert.Equal("Portal User", portalPayload.User.DisplayName);
        Assert.Equal("Alpha Team", extendedPayload.TeamName);
        Assert.Equal("1.2.2", extendedPayload.PreviousVersion);
    }

    [Fact]
    public async Task UsesUnknownTeamNameWhenServiceHasNoTeams()
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var entitiesService = Substitute.For<IEntitiesService>();
        var deploymentService = Substitute.For<IDeploymentsService>();

        entitiesService.GetEntity("cdp-portal-backend", Arg.Any<CancellationToken>())
            .Returns(new Entity
            {
                Name = "cdp-portal-backend", Type = EntityType.Microservice, Status = EntityStatus.Created
            });
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse());

        var service = new SnowDeploymentTriggerService(triggerWorkflowService, entitiesService, deploymentService,
            Options.Create(new SnowOptions { Workflows = new Dictionary<string, string> { ["prod"] = "deploy.yml" } }),
            NullLogger<SnowDeploymentTriggerService>.Instance);
        var statusChange = new ServiceStatusChange
        {
            DeploymentId = "deployment-123",
            Environment = "prod",
            OldStatus = "SERVICE_DEPLOYMENT_IN_PROGRESS",
            NewStatus = "SERVICE_DEPLOYMENT_COMPLETED",
            EntityId = "cdp-portal-backend",
            Version = "1.2.3",
            PreviousVersion = null,
            UserDisplayName = null
        };

        await service.TriggerDeploymentRecord(statusChange, TestContext.Current.CancellationToken);

        var call = triggerWorkflowService.ReceivedCalls().Single();
        var inputs = Assert.IsType<SnowDeploymentWorkflowInputs>(call.GetArguments()[2]);
        Assert.NotNull(inputs.ExtendedPayload);
        var extendedPayload = JsonSerializer.Deserialize<SnowExtendedPayload>(inputs.ExtendedPayload!);
        var portalPayload = JsonSerializer.Deserialize<SnowPortalPayload>(inputs.PortalPayload);

        Assert.NotNull(extendedPayload);
        Assert.NotNull(portalPayload);
        Assert.Equal(SnowPayloadDefaults.Unknown, extendedPayload.TeamName);
        Assert.Null(portalPayload.User);
    }

    [Fact]
    public async Task TriggersConfiguredWorkflowWhenOverridden()
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var entitiesService = Substitute.For<IEntitiesService>();
        var deploymentService = Substitute.For<IDeploymentsService>();

        entitiesService.GetEntity("cdp-portal-backend", Arg.Any<CancellationToken>())
            .Returns(new Entity
            {
                Name = "cdp-portal-backend", Type = EntityType.Microservice, Status = EntityStatus.Created
            });
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse());

        var service = new SnowDeploymentTriggerService(triggerWorkflowService, entitiesService, deploymentService,
            Options.Create(new SnowOptions
            {
                Workflows = new Dictionary<string, string> { ["infra-dev"] = "infra-dev.yml" }
            }),
            NullLogger<SnowDeploymentTriggerService>.Instance);
        var statusChange = new ServiceStatusChange
        {
            DeploymentId = "deployment-123",
            Environment = "infra-dev",
            OldStatus = "SERVICE_DEPLOYMENT_IN_PROGRESS",
            NewStatus = "SERVICE_DEPLOYMENT_COMPLETED",
            EntityId = "cdp-portal-backend",
            Version = "1.2.3"
        };

        await service.TriggerDeploymentRecord(statusChange, TestContext.Current.CancellationToken);

        await triggerWorkflowService.Received(1).TriggerWorkflow(
            "cdp-deployments-snow",
            "infra-dev.yml",
            Arg.Any<SnowDeploymentWorkflowInputs>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DoesNotTriggerWorkflowWhenEnvironmentIsNotConfigured()
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var entitiesService = Substitute.For<IEntitiesService>();
        var deploymentService = Substitute.For<IDeploymentsService>();

        var service = new SnowDeploymentTriggerService(
            triggerWorkflowService,
            entitiesService,
            deploymentService,
            Options.Create(new SnowOptions { Workflows = { ["prod"] = "deploy.yml" } }),
            NullLogger<SnowDeploymentTriggerService>.Instance);

        var statusChange = new ServiceStatusChange
        {
            DeploymentId = "deployment-123",
            Environment = "infra-dev",
            OldStatus = "SERVICE_DEPLOYMENT_IN_PROGRESS",
            NewStatus = "SERVICE_DEPLOYMENT_COMPLETED",
            EntityId = "cdp-portal-backend",
            Version = "1.2.3"
        };

        await service.TriggerDeploymentRecord(
            statusChange,
            TestContext.Current.CancellationToken);

        await triggerWorkflowService.DidNotReceive().TriggerWorkflow(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<SnowDeploymentWorkflowInputs>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordsRequestedWhenWorkflowIsDispatched()
    {
        var (service, triggerWorkflowService, deploymentService) = CreateService();
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse { WorkflowRunUrl = "https://github.com/run/1" });

        await service.TriggerDeploymentRecord(CompletedStatusChange(), TestContext.Current.CancellationToken);

        await deploymentService.Received(1).UpdateServiceNowChangeRequest(
            Arg.Is<ServiceNowChangeRequest>(cr =>
                cr.Status == ChangeRequestStatuses.Requested &&
                cr.WorkflowRunUrl == "https://github.com/run/1"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecordsFailedWhenWorkflowDispatchThrows()
    {
        var (service, triggerWorkflowService, deploymentService) = CreateService();
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GitHub is down"));

        await Assert.ThrowsAsync<SnowDispatchException>(() =>
            service.TriggerDeploymentRecord(CompletedStatusChange(), TestContext.Current.CancellationToken));

        await deploymentService.Received(1).UpdateServiceNowChangeRequest(
            Arg.Is<ServiceNowChangeRequest>(cr =>
                cr.Status == ChangeRequestStatuses.Failed &&
                cr.FailureStage == "dispatch" &&
                cr.FailureReason == "GitHub is down"),
            Arg.Any<CancellationToken>());
    }

    private static (SnowDeploymentTriggerService, ITriggerWorkflowService, IDeploymentsService) CreateService()
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var entitiesService = Substitute.For<IEntitiesService>();
        var deploymentService = Substitute.For<IDeploymentsService>();

        var service = new SnowDeploymentTriggerService(triggerWorkflowService, entitiesService, deploymentService,
            Options.Create(new SnowOptions { Workflows = { ["prod"] = "deploy.yml" } }),
            NullLogger<SnowDeploymentTriggerService>.Instance);

        return (service, triggerWorkflowService, deploymentService);
    }

    private static ServiceStatusChange CompletedStatusChange() => new()
    {
        DeploymentId = "deployment-123",
        Environment = "prod",
        OldStatus = "SERVICE_DEPLOYMENT_IN_PROGRESS",
        NewStatus = "SERVICE_DEPLOYMENT_COMPLETED",
        EntityId = "cdp-portal-backend",
        Version = "1.2.3"
    };

    private static readonly DateTime GoLive = new(2026, 10, 23, 0, 0, 0, DateTimeKind.Utc);

    private static (SnowDeploymentTriggerService, ITriggerWorkflowService, IDeploymentsService) CreateRetryService(
        Deployment? deployment)
    {
        var triggerWorkflowService = Substitute.For<ITriggerWorkflowService>();
        var deploymentService = Substitute.For<IDeploymentsService>();
        deploymentService.FindDeployment("deployment-123", Arg.Any<CancellationToken>()).Returns(deployment);
        deploymentService.ClaimServiceNowChangeRequestRetry(Arg.Any<Deployment>(), Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(true);

        var options = new SnowOptions
        {
            Workflows = { ["prod"] = "deploy.yml" },
            ChangeRequestsFrom = { ["prod"] = GoLive }
        };
        var service = new SnowDeploymentTriggerService(triggerWorkflowService, Substitute.For<IEntitiesService>(),
            deploymentService, Options.Create(options), NullLogger<SnowDeploymentTriggerService>.Instance);

        return (service, triggerWorkflowService, deploymentService);
    }

    private static Deployment CompletedDeployment(
        ServiceNowChangeRequest? changeRequest = null,
        DateTime? created = null,
        string lastDeploymentStatus = "SERVICE_DEPLOYMENT_COMPLETED") => new()
    {
        CdpDeploymentId = "deployment-123",
        Environment = "prod",
        Service = "cdp-portal-backend",
        Version = "1.2.3",
        Created = created ?? DateTime.UtcNow.AddHours(-1),
        LastDeploymentStatus = lastDeploymentStatus,
        ServiceNowChangeRequest = changeRequest
    };

    private static ServiceNowChangeRequest ChangeRequest(string status, DateTime? requestedAt = null) => new()
    {
        Status = status,
        CdpDeploymentId = "deployment-123",
        Service = "cdp-portal-backend",
        RequestedAt = requestedAt
    };

    public static TheoryData<string, Deployment?, SnowRetryResult> NotRetryableDeployments => new()
    {
        { "change request created", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Created)), SnowRetryResult.AlreadyHandled },
        { "attempts still running", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Pending, DateTime.UtcNow)), SnowRetryResult.AlreadyHandled },
        { "already retried in another tab", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested, DateTime.UtcNow)), SnowRetryResult.AlreadyHandled },
        { "request still on its way", CompletedDeployment(), SnowRetryResult.AlreadyHandled },
        { "deployment didn't complete", CompletedDeployment(lastDeploymentStatus: "SERVICE_DEPLOYMENT_FAILED"), SnowRetryResult.NotRetryable },
        { "deployed before go-live", CompletedDeployment(created: GoLive.AddDays(-1)), SnowRetryResult.NotRetryable }
    };

    [Theory]
    [MemberData(nameof(NotRetryableDeployments))]
    public async Task RetryRefusesWhenNothingNeedsRetrying(
        string reason,
        Deployment? deployment,
        SnowRetryResult expected)
    {
        var (service, triggerWorkflowService, _) = CreateRetryService(deployment);

        var result = await service.RetryDeploymentRecord("cdp-portal-backend", "deployment-123",
            TestContext.Current.CancellationToken);

        Assert.True(result == expected, reason);
        await triggerWorkflowService.DidNotReceiveWithAnyArgs()
            .TriggerWorkflow<SnowDeploymentWorkflowInputs>(default!, default!, default!, default);
    }

    [Fact]
    public async Task RetryReportsNotFoundForAnotherService()
    {
        var (service, _, _) = CreateRetryService(CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)));

        var result = await service.RetryDeploymentRecord("another-service", "deployment-123",
            TestContext.Current.CancellationToken);

        Assert.Equal(SnowRetryResult.NotFound, result);
    }

    public static TheoryData<string, Deployment> RetryableDeployments => new()
    {
        { "every attempt failed", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)) },
        { "no reply in time", CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Requested, DateTime.UtcNow.AddHours(-25))) },
        { "nothing recorded in time", CompletedDeployment(created: DateTime.UtcNow.AddHours(-25)) }
    };

    [Theory]
    [MemberData(nameof(RetryableDeployments))]
    public async Task RetrySendsTheRequestAgain(string reason, Deployment deployment)
    {
        var (service, triggerWorkflowService, deploymentService) = CreateRetryService(deployment);
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse { WorkflowRunUrl = "https://github.com/run/2" });

        var result = await service.RetryDeploymentRecord("cdp-portal-backend", "deployment-123",
            TestContext.Current.CancellationToken);

        Assert.True(result == SnowRetryResult.Requested, reason);
        await deploymentService.Received(1).UpdateServiceNowChangeRequest(
            Arg.Is<ServiceNowChangeRequest>(cr =>
                cr.Status == ChangeRequestStatuses.Requested && cr.RequestedAt != null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryStartsNoRunWhenAnotherClickClaimedItFirst()
    {
        var (service, triggerWorkflowService, deploymentService) =
            CreateRetryService(CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)));
        deploymentService.ClaimServiceNowChangeRequestRetry(Arg.Any<Deployment>(), Arg.Any<DateTime>(),
            Arg.Any<CancellationToken>()).Returns(false);

        var result = await service.RetryDeploymentRecord("cdp-portal-backend", "deployment-123",
            TestContext.Current.CancellationToken);

        Assert.Equal(SnowRetryResult.AlreadyHandled, result);
        await triggerWorkflowService.DidNotReceiveWithAnyArgs()
            .TriggerWorkflow<SnowDeploymentWorkflowInputs>(default!, default!, default!, default);
    }

    [Fact]
    public async Task RetryReportsWhenGitHubFails()
    {
        var (service, triggerWorkflowService, _) =
            CreateRetryService(CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)));
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("GitHub is down"));

        var result = await service.RetryDeploymentRecord("cdp-portal-backend", "deployment-123",
            TestContext.Current.CancellationToken);

        Assert.Equal(SnowRetryResult.DispatchFailed, result);
    }

    [Fact]
    public async Task RetryDoesNotReportGitHubWhenSavingTheRequestFails()
    {
        var (service, triggerWorkflowService, deploymentService) =
            CreateRetryService(CompletedDeployment(ChangeRequest(ChangeRequestStatuses.Failed)));
        triggerWorkflowService
            .TriggerWorkflow(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<SnowDeploymentWorkflowInputs>(),
                Arg.Any<CancellationToken>())
            .Returns(new GitHubTriggerWorkflowResponse { WorkflowRunUrl = "https://github.com/run/2" });
        deploymentService
            .UpdateServiceNowChangeRequest(Arg.Any<ServiceNowChangeRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Mongo is down"));

        // GitHub accepted the run, so this must not come back as a GitHub failure
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RetryDeploymentRecord("cdp-portal-backend", "deployment-123",
                TestContext.Current.CancellationToken));
    }
}
