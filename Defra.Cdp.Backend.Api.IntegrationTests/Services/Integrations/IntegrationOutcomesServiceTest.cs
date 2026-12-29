using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.IntegrationTests.Utils;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Integrations.Models;
using Defra.Cdp.Backend.Api.Services.Snow;
using Microsoft.Extensions.Logging.Abstractions;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.Integrations;

public class IntegrationOutcomesServiceTest(MongoContainerFixture fixture) : ServiceTest(fixture)
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static IntegrationOutcome Outcome(string environment, string outcome, string service, int minutesAgo) => new()
    {
        Integration = ServiceNowStatus.Integration,
        Outcome = outcome,
        Subject = service,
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

    private static async Task<ServiceNowHealth> HealthOf(IntegrationOutcomesService service, string environment)
    {
        var failures = await service.FailuresSinceLastSuccess(ServiceNowStatus.Integration, environment,
            Now - ServiceNowStatus.Lookback, TestContext.Current.CancellationToken);
        return ServiceNowStatus.Evaluate(failures, Now);
    }

    [Fact]
    public async Task DownAfterFailuresFromSeveralServices()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Success, "service-1", 200),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-3", 105));

        var status = await HealthOf(service, "prod");

        Assert.Equal(ServiceNowHealth.Down, status);
    }

    [Fact]
    public async Task UpWhenOnlyOneServiceFails()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Success, "service-2", 200),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 105));

        Assert.Equal(ServiceNowHealth.Up, (await HealthOf(service, "prod")));
    }

    [Fact]
    public async Task UpAgainAfterASuccess()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-3", 105),
            Outcome("prod", IntegrationOutcomeKinds.Success, "service-4", 30));

        Assert.Equal(ServiceNowHealth.Up, (await HealthOf(service, "prod")));
    }

    [Fact]
    public async Task EachEnvironmentHasItsOwnStatus()
    {
        var service = await ServiceWith(
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 140),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-2", 110),
            Outcome("prod", IntegrationOutcomeKinds.Failure, "service-3", 105));

        Assert.Equal(ServiceNowHealth.Down, (await HealthOf(service, "prod")));
        Assert.Equal(ServiceNowHealth.Up, (await HealthOf(service, "infra-dev")));
    }

    [Fact]
    public async Task RedeliveredOutcomeCountsOnce()
    {
        var failure = Outcome("prod", IntegrationOutcomeKinds.Failure, "service-1", 30);
        var service = await ServiceWith(failure, failure);

        var failures = await service.FailuresSinceLastSuccess(ServiceNowStatus.Integration, "prod",
            Now - ServiceNowStatus.Lookback, TestContext.Current.CancellationToken);

        Assert.Single(failures);
    }
}
