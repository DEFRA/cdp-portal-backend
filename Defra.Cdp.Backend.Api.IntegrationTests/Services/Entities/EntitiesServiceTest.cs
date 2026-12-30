using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.MonoLambda.Models;
using Defra.Cdp.Backend.Api.Services.Github;
using Defra.Cdp.Backend.Api.Services.Github.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Team = Defra.Cdp.Backend.Api.Services.Entities.Model.Team;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.Entities;

public class EntitiesServiceTest(MongoContainerFixture fixture) : MongoTestSupport(fixture)
{

    [Fact]
    public async Task WillAddAndRemoveTags()
    {
        var ct = TestContext.Current.CancellationToken;
        var logger = new NullLoggerFactory();
        var mongoFactory = CreateMongoDbClientFactory();
        var entitiesService = new EntitiesService(mongoFactory, logger);
        var entity = new Entity
        {
            Name = _fooRepository.Id,
            Teams = [],
            Status = Status.Created,
            Type = Type.Microservice
        };
        await entitiesService.Create(entity, ct);

        await entitiesService.AddTag(entity.Name, "tier 1", ct);
        await entitiesService.AddTag(entity.Name, "PRR", ct);
        var taggedEntity = await entitiesService.GetEntity(entity.Name, ct);

        Assert.Equivalent(taggedEntity?.Tags, new List<string> { "tier 1", "PRR" });

        await entitiesService.RemoveTag(entity.Name, "tier 1", ct);
        var untaggedEntity = await entitiesService.GetEntity(entity.Name, ct);
        Assert.Equivalent(untaggedEntity?.Tags, new List<string> { "PRR" });

    }
    
        
    [Fact]
    public async Task GetEntityIds_only_returns_entity_ids()
    {
        var mongoFactory = CreateMongoDbClientFactory();
        var service = new EntitiesService(mongoFactory, new NullLoggerFactory());

        var entity = new Entity
        {
            Name = _fooRepository.Id,
            Teams = [],
            Status = Status.Created,
            Type = Type.Microservice
        };
        
        await service.Create(entity, TestContext.Current.CancellationToken);
        var result = await service.GetEntityIds(new EntityMatcher(), TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.Equal([_fooRepository.Id], result);
    }

    
    [Fact]
    public async Task GetEntities_FiltersPartialNameAndTeamIdsTogether()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new EntitiesService(CreateMongoDbClientFactory(), new NullLoggerFactory());

        var platformService = new Entity
        {
            Name = "tenant-platform-service",
            Teams = [new Team { TeamId = "platform", Name = "Platform" }],
            Status = Status.Created,
            Type = Type.Microservice
        };

        var otherTeamService = new Entity
        {
            Name = "tenant-other-service",
            Teams = [new Team { TeamId = "other-team", Name = "Other Team" }],
            Status = Status.Created,
            Type = Type.Microservice
        };

        await service.Create(platformService, ct);
        await service.Create(otherTeamService, ct);

        var matcher = new EntityMatcher(PartialName: "tenant", TeamIds: ["platform"]);
        var results = await service.GetEntities(matcher, ct);

        Assert.Single(results);
        Assert.Equal("tenant-platform-service", results[0].Name);

        // The name is matched as text, not as a regex
        Assert.Empty(await service.GetEntities(new EntityMatcher(PartialName: "tenant("), ct));
        Assert.Empty(await service.GetEntities(new EntityMatcher(PartialName: "tenant.platform"), ct));
    }

    public static TheoryData<EntityMatcher, string[]> CombinedFilters => new()
    {
        { new EntityMatcher(Environment: "dev"), ["dev-db", "dev-db-decommissioned", "dev-no-db", "dev-suite"] },
        { new EntityMatcher(Environment: "dev", Types: [Type.TestSuite]), ["dev-suite"] },
        { new EntityMatcher(Environment: "dev", Statuses: [Status.Decommissioned]), ["dev-db-decommissioned"] },
        { new EntityMatcher(HasPostgres: true), ["dev-db", "dev-db-decommissioned", "prod-db"] },
        { new EntityMatcher(HasPostgres: true, TeamIds: ["platform"]), ["dev-db"] },
        { new EntityMatcher(HasPostgres: true, Statuses: [Status.Created]), ["dev-db", "prod-db"] },
        { new EntityMatcher(HasPostgres: true, Environment: "dev"), ["dev-db", "dev-db-decommissioned"] },
        { new EntityMatcher(HasPostgres: true, Environment: "dev", Statuses: [Status.Created]), ["dev-db"] }
    };

    [Theory]
    [MemberData(nameof(CombinedFilters))]
    public async Task GetEntityIds_AppliesEveryFilter(EntityMatcher matcher, string[] expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new EntitiesService(CreateMongoDbClientFactory(), new NullLoggerFactory());

        await service.Create(EntityIn("dev", "dev-db", hasDatabase: true, teamId: "platform"), ct);
        await service.Create(EntityIn("dev", "dev-no-db", hasDatabase: false, teamId: "platform"), ct);
        await service.Create(EntityIn("dev", "dev-db-decommissioned", hasDatabase: true,
            status: Status.Decommissioned), ct);
        await service.Create(EntityIn("dev", "dev-suite", hasDatabase: false, type: Type.TestSuite), ct);
        await service.Create(EntityIn("prod", "prod-db", hasDatabase: true), ct);

        Assert.Equal(expected, await service.GetEntityIds(matcher, ct));
    }

    private static Entity EntityIn(string environment, string name, bool hasDatabase, string teamId = "other",
        Type type = Type.Microservice, Status status = Status.Created) => new()
    {
        Name = name,
        Type = type,
        Status = status,
        Teams = [new Team { TeamId = teamId, Name = teamId }],
        Environments = new Dictionary<string, CdpTenant>
        {
            [environment] = new() { SqlDatabase = hasDatabase ? new TenantSqlDatabase() : null }
        }
    };

    private readonly Repository _fooRepository = new()
    {
        Id = "foo",
        IsArchived = false
    };
}