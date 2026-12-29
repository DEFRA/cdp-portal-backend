using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.MonoLambda.Models;
using Defra.Cdp.Backend.Api.Services.Notifications;
using Defra.Cdp.Backend.Api.Services.Shuttering;
using Defra.Cdp.Backend.Api.Services.Shuttering.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.Shuttering;

public class ShutteringTests(MongoContainerFixture fixture) : MongoTestSupport(fixture)
{
    private static IConfiguration EmptyConfig() => new ConfigurationBuilder().Build();
    private static IConfiguration TimeoutConfig(int seconds) =>
        new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ShutteringPendingTimeoutSeconds"] = seconds.ToString()
            }).Build();

    [Fact]
    public async Task TestShutteringStatus()
    {
        var connectionFactory = CreateMongoDbClientFactory();
        var entityService = new EntitiesService(connectionFactory, new NullLoggerFactory());
        var shutteringArchiveService = new ShutteringArchiveService(connectionFactory, new NullLoggerFactory());
        var notificationDispatcher = Substitute.For<INotificationDispatcher>();
        var shutteringService = new ShutteringService(connectionFactory, entityService, shutteringArchiveService, notificationDispatcher, EmptyConfig(), new NullLoggerFactory());
        var ct = TestContext.Current.CancellationToken;

        await entityService.Create(_entity, ct);
        await shutteringService.Register(new ShutteringRecord("prod", _entity.Name, "foo.com", "", true, new UserDetails(),
            DateTime.Now), ct);

        var states = await shutteringService.ShutteringStatesForService(_entity.Name, ct);
        Assert.Single(states);
        Assert.Equal(ShutteringStatus.PendingShuttered, states[0].Status);
        Assert.True(states[0].RequestedShuttered);

        var stateByUrl = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);
        Assert.NotNull(stateByUrl);
        Assert.Equal(ShutteringStatus.PendingShuttered, stateByUrl.Status);
        Assert.True(stateByUrl.RequestedShuttered);

        var missingState = await shutteringService.ShutteringStatesForService(_entity.Name, "bar.com", ct);
        Assert.Null(missingState);

        await notificationDispatcher.Received(1).Dispatch(
            Arg.Is<ShutteredEvent>(e =>
                e.Entity == _entity.Name &&
                e.Environment == "prod" &&
                e.Url == "foo.com"),
            ct);
    }

    [Fact]
    public async Task TestShutteringStatusIsDrivenFromEntity()
    {
        var connectionFactory = CreateMongoDbClientFactory();
        var entitiesCollection = connectionFactory.GetCollection<Entity>("entities");
        var entityService = new EntitiesService(connectionFactory, new NullLoggerFactory());
        var shutteringArchiveService = new ShutteringArchiveService(connectionFactory, new NullLoggerFactory());
        var notificationDispatcher = Substitute.For<INotificationDispatcher>();
        var shutteringService = new ShutteringService(connectionFactory, entityService, shutteringArchiveService, notificationDispatcher, EmptyConfig(), new NullLoggerFactory());
        var ct = TestContext.Current.CancellationToken;

        await entityService.Create(_entity, ct);
        await shutteringService.Register(new ShutteringRecord("prod", _entity.Name, "foo.com", "", true, new UserDetails(),
            DateTime.Now), ct);


        // requested true, actual false
        var status = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);
        Assert.NotNull(status);
        Assert.Equal(ShutteringStatus.PendingShuttered, status.Status);
        Assert.True(status.RequestedShuttered);

        // Update entity so that shuttering is complete
        var updatedEntity = await entityService.GetEntity(_entity.Name, ct);
        Assert.NotNull(updatedEntity);

        updatedEntity.Environments["prod"].Urls["foo.com"].Shuttered = true;
        await entitiesCollection.ReplaceOneAsync(e => e.Name == _entity.Name, updatedEntity, cancellationToken: ct);

        // requested true, actual true
        status = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);
        Assert.NotNull(status);
        Assert.Equal(ShutteringStatus.Shuttered, status.Status);
        Assert.True(status.RequestedShuttered);

        // Unshutter the service 
        await shutteringService.Register(new ShutteringRecord("prod", _entity.Name, "foo.com", "", false, new UserDetails(),
            DateTime.Now), ct);

        // requested false, actual true
        status = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);
        Assert.NotNull(status);
        Assert.Equal(ShutteringStatus.PendingActive, status.Status);
        Assert.False(status.RequestedShuttered);

        // Entity updates with the new status
        updatedEntity.Environments["prod"].Urls["foo.com"].Shuttered = false;
        await entitiesCollection.ReplaceOneAsync(e => e.Name == _entity.Name, updatedEntity, cancellationToken: ct);

        // requested false, actual false
        status = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);
        Assert.NotNull(status);
        Assert.Equal(ShutteringStatus.Active, status.Status);
        Assert.False(status.RequestedShuttered);

        await notificationDispatcher.Received(1).Dispatch(Arg.Any<ShutteredEvent>(), ct);
        await notificationDispatcher.Received(1).Dispatch(Arg.Any<UnshutteredEvent>(), ct);
    }

    [Fact]
    public async Task TestShutteringPendingStatusTimesOut()
    {
        var connectionFactory = CreateMongoDbClientFactory();
        var entityService = new EntitiesService(connectionFactory, new NullLoggerFactory());
        var shutteringArchiveService = new ShutteringArchiveService(connectionFactory, new NullLoggerFactory());
        var notificationDispatcher = Substitute.For<INotificationDispatcher>();
        var shutteringService = new ShutteringService(
            connectionFactory,
            entityService,
            shutteringArchiveService,
            notificationDispatcher,
            TimeoutConfig(60),
            new NullLoggerFactory());
        var ct = TestContext.Current.CancellationToken;

        await entityService.Create(_entity, ct);
        await shutteringService.Register(new ShutteringRecord(
            "prod",
            _entity.Name,
            "foo.com",
            "",
            true,
            new UserDetails(),
            DateTime.UtcNow.AddSeconds(-120)), ct);

        var status = await shutteringService.ShutteringStatesForService(_entity.Name, "foo.com", ct);

        Assert.NotNull(status);
        Assert.Equal(ShutteringStatus.Active, status.Status);
        Assert.True(status.RequestedShuttered);
    }


    private readonly Entity _entity = new()
    {
        Name = "foo",
        Teams = [],
        Status = Status.Created,
        Environments = new Dictionary<string, CdpTenant>
        {
            {"prod", new CdpTenant
            {
                Urls = new Dictionary<string, TenantUrl>
                {
                    {"foo.com", new TenantUrl { Shuttered = false, Type = "vanity", Enabled = true }},
                    {"foo.internal.cdp", new TenantUrl { Shuttered = false, Type = "internal", Enabled = true }}
                }
            }}
        }
    };


}