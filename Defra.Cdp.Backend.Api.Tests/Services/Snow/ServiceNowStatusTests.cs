using Defra.Cdp.Backend.Api.Services.Integrations.Models;
using Defra.Cdp.Backend.Api.Services.Snow;

namespace Defra.Cdp.Backend.Api.Tests.Services.Snow;

public class ServiceNowStatusTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static IntegrationOutcome Failure(string service, int minutesAgo) => new()
    {
        Integration = ServiceNowStatus.Integration,
        Outcome = IntegrationOutcomeKinds.Failure,
        Subject = service,
        Environment = "prod",
        At = Now.AddMinutes(-minutesAgo)
    };

    private static ServiceNowHealth Evaluate(params IntegrationOutcome[] failures) =>
        ServiceNowStatus.Evaluate(failures, Now);

    [Fact]
    public void UpWithoutFailures()
    {
        Assert.Equal(ServiceNowHealth.Up, Evaluate());
    }

    [Fact]
    public void DownAfterThreeFailuresFromTwoServices()
    {
        var status = Evaluate(Failure("service-1", 140), Failure("service-1", 110), Failure("service-2", 105));

        Assert.Equal(ServiceNowHealth.Down, status);
    }

    [Fact]
    public void WorksWhateverTheOrderOfFailures()
    {
        var status = Evaluate(Failure("service-2", 105), Failure("service-1", 140), Failure("service-1", 110));

        Assert.Equal(ServiceNowHealth.Down, status);
    }

    [Fact]
    public void UpWhenOneServiceKeepsFailing()
    {
        Assert.Equal(ServiceNowHealth.Up, Evaluate(Failure("service-1", 90), Failure("service-1", 60), Failure("service-1", 30)));
    }

    [Fact]
    public void UpWithTooFewFailures()
    {
        Assert.Equal(ServiceNowHealth.Up, Evaluate(Failure("service-1", 60), Failure("service-2", 30)));
    }

    [Fact]
    public void UnknownWhenTheNewestFailureIsOverThreeHoursOld()
    {
        Assert.Equal(ServiceNowHealth.Unknown, Evaluate(Failure("service-1", 300), Failure("service-2", 250), Failure("service-3", 200)));
    }
}
