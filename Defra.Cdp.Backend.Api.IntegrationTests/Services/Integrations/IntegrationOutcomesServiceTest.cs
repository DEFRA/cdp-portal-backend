using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.IntegrationTests.Utils;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Snow;
using Microsoft.Extensions.Logging.Abstractions;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.Integrations;

public class IntegrationOutcomesServiceTest(MongoContainerFixture fixture) : ServiceTest(fixture)
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static IntegrationOutcome Outcome(string environment, string outcome, string deployment, int minutesAgo) => new()
    {
        Integration = ServiceNowStatus.Integration,
        Operation = ServiceNowStatus.Operation,
        Outcome = outcome,
        Subject = deployment,
        Environment = environment,
        At = Now.AddMinutes(-minutesAgo)
    };

    private async Task<IntegrationOutcomesService> ServiceWith(params IntegrationOutcome[] outcomes)
    {
        var service = new IntegrationOutcomesService(CreateMongoDbClientFactory(), new NullLoggerFactory());
        foreach (var outcome in outcomes)
        {
            await service.Record(outcome, TestContext.Current.CancellationToken);
        }

        return service;
    }

    private static async Task<ServiceNowState> StatusOf(IntegrationOutcomesService service, string environment)
    {
        var failures = await service.FailuresSinceLastSuccess(ServiceNowStatus.Integration, environment,
            Now - ServiceNowStatus.Lookback, TestContext.Current.CancellationToken);
        return ServiceNowStatus.Evaluate(failures, Now);
    }

    [Fact]
    public async Task DownAfterFailuresFromSeveralDeployments()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Success, "deployment-1", 200),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-3", 105));

        var status = await StatusOf(service, "prod");

        Assert.Equal(ServiceNowStatus.Down, status.Status);
        Assert.Equal(Now.AddMinutes(-140), status.Since);
    }

    [Fact]
    public async Task UpWhenOnlyOneDeploymentFails()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Success, "deployment-2", 200),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 105));

        Assert.Equal(ServiceNowStatus.Up, (await StatusOf(service, "prod")).Status);
    }

    [Fact]
    public async Task UpAgainAfterASuccess()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-3", 105),
            Outcome("prod", IntegrationOutcomeKinds.Success, "deployment-4", 30));

        Assert.Equal(ServiceNowStatus.Up, (await StatusOf(service, "prod")).Status);
    }

    [Fact]
    public async Task EachEnvironmentHasItsOwnStatus()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "deployment-3", 105));

        Assert.Equal(ServiceNowStatus.Down, (await StatusOf(service, "prod")).Status);
        Assert.Equal(ServiceNowStatus.Up, (await StatusOf(service, "infra-dev")).Status);
    }
}
