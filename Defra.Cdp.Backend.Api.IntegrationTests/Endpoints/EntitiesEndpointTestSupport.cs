using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Defra.Cdp.Backend.Api.Endpoints;
using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.Scheduler;
using Defra.Cdp.Backend.Api.Services.Scheduler.Model;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Team = Defra.Cdp.Backend.Api.Services.Entities.Model.Team;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Endpoints;

public class EntitiesEndpointTestSupport : MongoTestSupport
{
    private const string TestSuiteSchedule = """
        {
          "task": {
            "type": "DeployTestSuite",
            "environment": "dev",
            "cpu": 512,
            "memory": 1024
          },
          "config": {
            "frequency": "WEEKLY",
            "time": "13:45",
            "daysOfWeek": ["Friday", "Saturday"]
          }
        }
        """;

    private const string DeployServiceSchedule = """
        {
          "task": {
            "type": "DeployService",
            "environments": ["infra-dev", "prod"]
          },
          "config": {
            "frequency": "DAILY",
            "time": "02:15"
          }
        }
        """;

    private readonly IEntitiesService _entitiesService;
    private readonly ISchedulerService _schedulerService;

    // Create Server
    private readonly IHost _host;

    public EntitiesEndpointTestSupport(MongoContainerFixture fixture) : base(fixture)
    {
        var mongoFactory = CreateMongoDbClientFactory();
        _entitiesService = new EntitiesService(mongoFactory, new NullLoggerFactory());
        _schedulerService = new SchedulerService(mongoFactory, new NullLoggerFactory());

        _host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddAuthentication(TestAuthHandler.SchemeName)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                    services.AddSingleton(_entitiesService);
                    services.AddSingleton(_schedulerService);
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseEndpoints(endpoints => { endpoints.MapEntitiesEndpoint(); });
                });
            })
            .Start();

        // insert test data
        var tasks = TestData().Select(e => _entitiesService.Create(e, CancellationToken.None));
        Task.WaitAll(tasks.ToArray(), CancellationToken.None);

    }

    [Fact]
    public async Task Should_return_404_when_entity_is_missing()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities/missing-entity", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
    }

    [Fact]
    public async Task Should_return_entity_when_it_exists()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities/foo-frontend", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var resultAsString = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var entity = JsonSerializer.Deserialize<Entity>(resultAsString);
        Assert.Equal("foo-frontend", entity?.Name);
    }

    [Fact]
    public async Task Should_return_filters_for_everything()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities/filters", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var filters = JsonSerializer.Deserialize<EntitiesService.EntityFilters>(body);

        var allEntityNames = TestData().Select(e => e.Name).ToList();
        allEntityNames.Sort();
        Assert.Equal(allEntityNames, filters?.Entities);
    }


    [Fact]
    public async Task Should_return_filters_by_status()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities/filters?status=Creating", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var filters = JsonSerializer.Deserialize<EntitiesService.EntityFilters>(body);

        var allEntityNames = TestData().Where(e => e.Status == Status.Creating).Select(e => e.Name).ToList();
        allEntityNames.Sort();
        Assert.Equal(allEntityNames, filters?.Entities);
    }

    [Fact]
    public async Task Should_return_filters_by_type()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities/filters?type=TestSuite", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var filters = JsonSerializer.Deserialize<EntitiesService.EntityFilters>(body);

        var expected = TestData().Where(e => e.Type == Type.TestSuite).Select(e => e.Name).ToList();
        expected.Sort();
        Assert.Equal(expected, filters?.Entities);
    }

    [Fact]
    public async Task Should_list_all_entities()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var entities = JsonSerializer.Deserialize<List<Entity>>(body);
        Assert.NotNull(entities);
        Assert.NotEmpty(entities);

        var expected = TestData().Select(e => e.Name).ToList();
        expected.Sort();
        var entitiesReturned = entities.Select(e => e.Name).ToList();
        Assert.Equal(expected, entitiesReturned);
    }


    [Fact]
    public async Task Should_list_entities_by_team()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities?teamIds=platform", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var entities = JsonSerializer.Deserialize<List<Entity>>(body);
        Assert.NotNull(entities);

        var expected = TestData().Where(e => e.Teams.Exists(t => t.TeamId == "platform")).Select(e => e.Name).ToList();
        expected.Sort();
        var entitiesReturned = entities.Select(e => e.Name).ToList();
        Assert.Equal(expected, entitiesReturned);
    }


    [Fact]
    public async Task Should_list_entities_by_type()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities?type=TestSuite", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var entities = JsonSerializer.Deserialize<List<Entity>>(body);
        Assert.NotNull(entities);
        Assert.NotEmpty(entities);

        Assert.True(entities.TrueForAll(e => e.Type == Type.TestSuite));
    }


    [Fact]
    public async Task Should_list_entities_by_status()
    {
        var client = _host.GetTestClient();
        var result = await client.GetAsync("/entities?status=Creating", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);

        var body = await result.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var entities = JsonSerializer.Deserialize<List<Entity>>(body);
        Assert.NotNull(entities);
        Assert.NotEmpty(entities);

        Assert.True(entities.TrueForAll(e => e.Status == Status.Creating));
    }

    [Fact]
    public async Task Should_create_test_suite_schedule()
    {
        var response = await Send(HttpMethod.Post, "/entities/baz-tests/schedules", OwnerOf("platform"), TestSuiteSchedule);
        await AssertStatus(HttpStatusCode.Created, response);

        var schedule = Assert.Single(await SchedulesFor("baz-tests"));
        Assert.Equal($"/entities/baz-tests/schedules/{schedule.Id}", response.Headers.Location?.ToString());
        Assert.True(schedule.Enabled);

        var task = Assert.IsType<MongoTestSuiteScheduleTask>(schedule.Task);
        Assert.Equal("dev", task.Environment);
        Assert.Equal(512, task.Cpu);
        Assert.Equal(1024, task.Memory);
    }

    [Fact]
    public async Task Should_create_deploy_service_schedule()
    {
        var response = await Send(HttpMethod.Post, "/entities/foo-backend/schedules", OwnerOf("platform"), DeployServiceSchedule);
        await AssertStatus(HttpStatusCode.Created, response);

        var schedule = Assert.Single(await SchedulesFor("foo-backend"));
        var task = Assert.IsType<MongoDeployServiceScheduleTask>(schedule.Task);
        Assert.Equal(["infra-dev", "prod"], task.Environments);
    }

    [Fact]
    public async Task Should_record_the_signed_in_user_on_a_new_schedule()
    {
        await CreateSchedule("foo-backend", DeployServiceSchedule);

        var schedule = Assert.Single(await SchedulesFor("foo-backend"));
        Assert.Equal(TestAuthHandler.UserId, schedule.User.Id);
        Assert.Equal(TestAuthHandler.UserName, schedule.User.DisplayName);
    }

    [Fact]
    public async Task Should_let_an_admin_create_a_schedule_for_any_entity()
    {
        var response = await Send(HttpMethod.Post, "/entities/bar-backend/schedules", "permission:admin", DeployServiceSchedule);
        await AssertStatus(HttpStatusCode.Created, response);
    }

    // null is a request that isn't signed in
    [Theory]
    [InlineData(null)]
    [InlineData("permission:serviceOwner:team:tenant")]
    public async Task Should_only_let_owners_change_schedules(string? scope)
    {
        var id = await CreateSchedule("foo-backend", DeployServiceSchedule);
        var url = $"/entities/foo-backend/schedules/{id}";
        var disabled = DeployServiceSchedule.Replace("\"task\":", "\"enabled\": false, \"task\":");

        await AssertStatus(HttpStatusCode.Forbidden,
            await Send(HttpMethod.Post, "/entities/foo-backend/schedules", scope, DeployServiceSchedule));
        await AssertStatus(HttpStatusCode.Forbidden, await Send(HttpMethod.Patch, url, scope, disabled));
        await AssertStatus(HttpStatusCode.Forbidden, await Send(HttpMethod.Delete, url, scope));

        var schedule = Assert.Single(await SchedulesFor("foo-backend"));
        Assert.Equal(id, schedule.Id);
        Assert.True(schedule.Enabled);
    }

    [Theory]
    [InlineData("foo-backend", TestSuiteSchedule)]
    [InlineData("baz-tests", DeployServiceSchedule)]
    public async Task Should_reject_a_schedule_that_does_not_match_the_entity_type(string entity, string body)
    {
        var response = await Send(HttpMethod.Post, $"/entities/{entity}/schedules", OwnerOf("platform"), body);
        await AssertStatus(HttpStatusCode.Conflict, response);
        Assert.Empty(await SchedulesFor(entity));
    }

    [Fact]
    public async Task Should_reject_a_one_off_schedule_in_the_past()
    {
        const string body = """
            {
              "task": { "type": "DeployService", "environments": ["dev"] },
              "config": { "frequency": "ONCE", "runAt": "2020-01-01T10:00:00" }
            }
            """;

        var response = await Send(HttpMethod.Post, "/entities/foo-backend/schedules", OwnerOf("platform"), body);
        await AssertStatus(HttpStatusCode.BadRequest, response);
        Assert.Contains("runAt must be in the future.",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await SchedulesFor("foo-backend"));
    }

    [Fact]
    public async Task Should_list_only_the_schedules_of_the_entity()
    {
        var id = await CreateSchedule("foo-backend", DeployServiceSchedule);
        await CreateSchedule("baz-tests", TestSuiteSchedule);

        var response = await Send(HttpMethod.Get, "/entities/foo-backend/schedules");
        await AssertStatus(HttpStatusCode.OK, response);

        var schedules = await ReadJson(response);
        Assert.Equal(1, schedules.GetArrayLength());
        Assert.Equal(id, schedules[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task Should_get_a_schedule_by_id()
    {
        var id = await CreateSchedule("foo-backend", DeployServiceSchedule);

        var response = await Send(HttpMethod.Get, $"/entities/foo-backend/schedules/{id}");
        await AssertStatus(HttpStatusCode.OK, response);
        Assert.Equal(id, (await ReadJson(response)).GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("/entities/missing-entity/schedules")]
    [InlineData("/entities/missing-entity/schedules/missing-schedule")]
    [InlineData("/entities/foo-backend/schedules/missing-schedule")]
    public async Task Should_return_404_when_schedule_or_its_entity_is_missing(string url)
    {
        await AssertStatus(HttpStatusCode.NotFound, await Send(HttpMethod.Get, url));
    }

    [Fact]
    public async Task Should_update_a_schedule()
    {
        var id = await CreateSchedule("foo-backend", DeployServiceSchedule);
        const string body = """
            {
              "enabled": false,
              "task": { "type": "DeployService", "environments": ["test"] },
              "config": { "frequency": "DAILY", "time": "09:30" }
            }
            """;

        var response = await Send(HttpMethod.Patch, $"/entities/foo-backend/schedules/{id}", OwnerOf("platform"), body);
        await AssertStatus(HttpStatusCode.OK, response);

        var schedule = Assert.Single(await SchedulesFor("foo-backend"));
        Assert.Equal(id, schedule.Id);
        Assert.False(schedule.Enabled);
        Assert.Equal("30 9 * * *", schedule.Cron);
        Assert.Equal(["test"], Assert.IsType<MongoDeployServiceScheduleTask>(schedule.Task).Environments);
    }

    [Fact]
    public async Task Should_return_404_when_updating_a_missing_schedule()
    {
        var response = await Send(HttpMethod.Patch, "/entities/foo-backend/schedules/missing-schedule",
            OwnerOf("platform"), DeployServiceSchedule);
        await AssertStatus(HttpStatusCode.NotFound, response);
    }

    [Fact]
    public async Task Should_delete_a_schedule()
    {
        var id = await CreateSchedule("foo-backend", DeployServiceSchedule);

        var response = await Send(HttpMethod.Delete, $"/entities/foo-backend/schedules/{id}", OwnerOf("platform"));
        await AssertStatus(HttpStatusCode.NoContent, response);
        Assert.Empty(await SchedulesFor("foo-backend"));
    }

    private static string OwnerOf(string teamId) => $"permission:serviceOwner:team:{teamId}";

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? scope = null, string? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (scope != null) request.Headers.Add(TestAuthHandler.ScopeHeader, scope);
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await _host.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
    }

    private async Task<string> CreateSchedule(string entity, string body)
    {
        var response = await Send(HttpMethod.Post, $"/entities/{entity}/schedules", OwnerOf("platform"), body);
        await AssertStatus(HttpStatusCode.Created, response);
        return (await ReadJson(response)).GetProperty("id").GetString()!;
    }

    private Task<List<MongoSchedule>> SchedulesFor(string entity) =>
        _schedulerService.FetchSchedules(new ScheduleMatchers { EntityId = entity }, TestContext.Current.CancellationToken);

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task AssertStatus(HttpStatusCode expected, HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(expected == response.StatusCode, $"Expected {expected} but got {response.StatusCode}. body: {body}");
    }

    // Signs in a user with the scope named in the request header
    private class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Test";
        public const string ScopeHeader = "X-Test-Scope";
        public const string UserId = "90552794-0613-4023-819a-512aa9d40023";
        public const string UserName = "Test User";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(ScopeHeader, out var scope))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "subject-1"),
                new Claim("oid", UserId),
                new Claim("name", UserName),
                new Claim("cdp", scope.ToString())
            ], SchemeName);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private static Entity[] TestData()
    {
        Entity[] entities =
        [
            new()
            {
                Name = "foo-frontend",
                Teams = [new Team { Name = "Platform", TeamId = "platform" }],
                Status = Status.Created,
                Type = Type.Microservice,
                SubType = SubType.Frontend,
            },
            new()
            {
                Name = "foo-backend",
                Teams = [new Team { Name = "Platform", TeamId = "platform" }],
                Status = Status.Created,
                Type = Type.Microservice,
                SubType = SubType.Backend
            },
            new()
            {
                Name = "bar-backend",
                Teams = [new Team { Name = "Tenant", TeamId = "tenant" }],
                Status = Status.Created,
                Type = Type.Microservice,
                SubType = SubType.Backend
            },
            new()
            {
                Name = "baz-tests",
                Teams =
                [
                    new Team { Name = "Platform", TeamId = "platform" }, new Team { Name = "Tenant", TeamId = "tenant" }
                ],
                Status = Status.Created,
                Type = Type.TestSuite
            },
            new()
            {
                Name = "not-done-yet-backend",
                Teams =
                [
                    new Team { Name = "Tenant", TeamId = "tenant" }
                ],
                Status = Status.Creating,
                Type = Type.Microservice,
                SubType = SubType.Backend
            }
        ];
        return entities;
    }
}
