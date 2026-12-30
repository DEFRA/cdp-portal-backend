using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Endpoints;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.Github.ScheduledTasks;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Secrets;
using Defra.Cdp.Backend.Api.Services.Snow;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using Defra.Cdp.Backend.Api.Utils.Clients;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Endpoints;

public class DeploymentsEndpointTests : IDisposable
{
    private const string RetryUrl = "/entities/foo-backend/deployments/deployment-123/servicenow-change-request/retry";

    private readonly IDeploymentsService _deploymentsService = Substitute.For<IDeploymentsService>();
    private readonly ISnowDeploymentTriggerService _snowService = Substitute.For<ISnowDeploymentTriggerService>();
    private readonly IHost _host;

    public DeploymentsEndpointTests()
    {
        var entitiesService = Substitute.For<IEntitiesService>();
        entitiesService.GetEntity("foo-backend", Arg.Any<CancellationToken>())
            .Returns(new Entity { Name = "foo-backend", Teams = [new Team { Name = "Foo", TeamId = "foo" }] });

        _host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddAuthentication(TestAuthHandler.Scheme)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
                    services.AddSingleton(_deploymentsService);
                    services.AddSingleton(_snowService);
                    services.AddSingleton(entitiesService);
                    services.AddSingleton(Substitute.For<ISecretsService>());
                    services.AddSingleton(Substitute.For<IUserServiceBackendClient>());
                    services.AddSingleton(Options.Create(new SnowOptions
                    {
                        Workflows = { ["prod"] = "deploy.yml" },
                        ChangeRequestsFrom = { ["prod"] = new DateTimeOffset(2026, 10, 23, 0, 0, 0, TimeSpan.Zero) }
                    }));
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseEndpoints(endpoints => endpoints.MapDeploymentsEndpoint());
                });
            })
            .Start();
    }

    public void Dispose() => _host.Dispose();

    public static TheoryData<SnowRetryResult, HttpStatusCode> RetryResults => new()
    {
        { SnowRetryResult.Requested, HttpStatusCode.Accepted },
        { SnowRetryResult.NotFound, HttpStatusCode.NotFound },
        { SnowRetryResult.AlreadyHandled, HttpStatusCode.Conflict },
        { SnowRetryResult.NotRetryable, HttpStatusCode.Conflict },
        { SnowRetryResult.DispatchFailed, HttpStatusCode.BadGateway }
    };

    [Theory]
    [MemberData(nameof(RetryResults))]
    public async Task RetryAnswersWithTheStatusForEachResult(SnowRetryResult result, HttpStatusCode expected)
    {
        _snowService.RetryDeploymentRecord("foo-backend", "deployment-123", Arg.Any<CancellationToken>())
            .Returns(result);

        var response = await Client(team: "foo").PostAsync(RetryUrl, null, TestContext.Current.CancellationToken);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task RetryIsForbiddenToUsersOutsideTheOwningTeams()
    {
        var response = await Client(team: "another-team").PostAsync(RetryUrl, null,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _snowService.DidNotReceiveWithAnyArgs().RetryDeploymentRecord(default!, default!, default);
    }

    [Fact]
    public async Task DeploymentHasItsChangeRecord()
    {
        _deploymentsService.FindDeployment("deployment-123", Arg.Any<CancellationToken>())
            .Returns(FailedDeployment());

        var json = await GetJson("/deployments/deployment-123");

        AssertFailedChangeRecord(json);
    }

    [Fact]
    public async Task DeploymentsListHasEachChangeRecord()
    {
        _deploymentsService.FindLatestWithMigrations(Arg.Any<DeploymentMatchers>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new Paginated<DeploymentOrMigration>(
                [new DeploymentOrMigration { Deployment = FailedDeployment() }], 1, 50, 1));

        var json = await GetJson("/deployments-with-migrations?environment=prod");

        AssertFailedChangeRecord(json.GetProperty("data")[0].GetProperty("deployment"));
    }

    [Theory]
    [InlineData("/deployments?from=yesterday-ish")]
    [InlineData("/deployments-with-migrations?to=not-a-date")]
    [InlineData("/running-services?from=not-a-date")]
    public async Task InvalidDatesAreABadRequest(string url)
    {
        var response = await Client(team: "foo").GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OutOfRangePagingIsCorrected()
    {
        _deploymentsService.FindLatestWithMigrations(default!, default, default, default, default)
            .ReturnsForAnyArgs(new Paginated<DeploymentOrMigration>([], 1, 50, 1));

        await GetJson("/deployments-with-migrations?page=0&size=0&offset=-1");

        await _deploymentsService.Received().FindLatestWithMigrations(Arg.Any<DeploymentMatchers>(), 0, 1, 50,
            Arg.Any<CancellationToken>());
    }

    private static void AssertFailedChangeRecord(JsonElement deployment)
    {
        var changeRecord = deployment.GetProperty("changeRecord");
        Assert.Equal("failed", changeRecord.GetProperty("state").GetString());
        Assert.True(changeRecord.GetProperty("retryable").GetBoolean());
        // The rules work from these, so the API doesn't expose them
        Assert.False(deployment.GetProperty("serviceNowChangeRequest").TryGetProperty("requestedAt", out _));
    }

    private static Deployment FailedDeployment() => new()
    {
        CdpDeploymentId = "deployment-123",
        Environment = "prod",
        Service = "foo-backend",
        Created = DateTime.UtcNow.AddHours(-1),
        Status = "running",
        LastDeploymentStatus = "SERVICE_DEPLOYMENT_COMPLETED",
        ServiceNowChangeRequest = new ServiceNowChangeRequest
        {
            CdpDeploymentId = "deployment-123",
            Service = "foo-backend",
            Status = ChangeRequestStatuses.Failed,
            RequestedAt = DateTime.UtcNow.AddHours(-1)
        }
    };

    private async Task<JsonElement> GetJson(string url)
    {
        var response = await Client(team: "foo").GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(body).RootElement;
    }

    private HttpClient Client(string team)
    {
        var client = _host.GetTestClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.TeamHeader, team);
        return client;
    }

    // Signs in a service owner of the team named in the request header
    private class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "Test";
        public const string TeamHeader = "X-Test-Team";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(TeamHeader, out var team))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "user-1"),
                new Claim("cdp", $"permission:serviceOwner:team:{team}")
            ], Scheme);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
