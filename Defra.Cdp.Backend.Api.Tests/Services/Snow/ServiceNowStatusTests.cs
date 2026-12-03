using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Snow;

namespace Defra.Cdp.Backend.Api.Tests.Services.Snow;

public class ServiceNowStatusTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    private static IntegrationOutcome Failure(string deployment, int minutesAgo) => new()
    {
        Integration = ServiceNowStatus.Integration,
        Operation = ServiceNowStatus.Operation,
        Outcome = IntegrationOutcomeKinds.Failure,
        Subject = deployment,
        Environment = "prod",
        At = Now.AddMinutes(-minutesAgo)
    };

    private static ServiceNowState Evaluate(params IntegrationOutcome[] failures) =>
        ServiceNowStatus.Evaluate(failures, Now);

    [Fact]
    public void UpWithoutFailures()
    {
        Assert.Equal(ServiceNowStatus.Up, Evaluate().Status);
    }

    [Fact]
    public void DownAfterThreeFailuresFromTwoDeployments()
    {
        var status = Evaluate(Failure("deployment-1", 140), Failure("deployment-1", 110), Failure("deployment-2", 105));

        Assert.Equal(ServiceNowStatus.Down, status.Status);
        Assert.Equal(Now.AddMinutes(-140), status.Since);
    }

    [Fact]
    public void WorksWhateverTheOrderOfFailures()
    {
        var status = Evaluate(Failure("deployment-2", 105), Failure("deployment-1", 140), Failure("deployment-1", 110));

        Assert.Equal(ServiceNowStatus.Down, status.Status);
        Assert.Equal(Now.AddMinutes(-140), status.Since);
    }

    [Fact]
    public void UpWhenOneDeploymentKeepsFailing()
    {
        Assert.Equal(ServiceNowStatus.Up, Evaluate(Failure("deployment-1", 90), Failure("deployment-1", 60), Failure("deployment-1", 30)).Status);
    }

    [Fact]
    public void UpWithTooFewFailures()
    {
        Assert.Equal(ServiceNowStatus.Up, Evaluate(Failure("deployment-1", 60), Failure("deployment-2", 30)).Status);
    }

    [Fact]
    public void UnknownWhenTheNewestFailureIsOverThreeHoursOld()
    {
        Assert.Equal(ServiceNowStatus.Unknown, Evaluate(Failure("deployment-1", 300), Failure("deployment-2", 250), Failure("deployment-3", 200)).Status);
    }
}
