using System.Text.Json;
using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.IntegrationTests.Utils;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers.Models;
using Microsoft.Extensions.Logging;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.AutoDeploymentTriggers;

public class AutoDeploymentTriggerServiceTest(MongoContainerFixture fixture) : ServiceTest(fixture)
{
    [Fact]
    public async Task AutoDeploymentTriggerOverwritesExistingTrigger()
    {
        var mongoFactory = CreateMongoDbClientFactory();
        var autoDeploymentTriggerService = new AutoDeploymentTriggerService(mongoFactory, new LoggerFactory());

        var triggers = await autoDeploymentTriggerService.FindAll(TestContext.Current.CancellationToken);
        Assert.Empty(triggers);

        var trigger = JsonSerializer.Deserialize<AutoDeploymentTrigger>("""
                                                                        {
                                                                                "serviceName": "cdp-portal-frontend",
                                                                                "environments":
                                                                                    [
                                                                                       "infra-dev",
                                                                                       "development"
                                                                                    ]
                                                                        }
                                                                        """)!;

        await autoDeploymentTriggerService.PersistTrigger(trigger, TestContext.Current.CancellationToken);
        var triggerFromDb =
            await autoDeploymentTriggerService.FindForService("cdp-portal-frontend",
                TestContext.Current.CancellationToken);

        Assert.NotNull(triggerFromDb);
        Assert.Equal("cdp-portal-frontend", triggerFromDb.ServiceName);
        Assert.Equal(2, triggerFromDb.Environments.Count);
        Assert.Equal(["infra-dev", "development"], triggerFromDb.Environments);

        var updatedTrigger = JsonSerializer.Deserialize<AutoDeploymentTrigger>("""
                                                                               {
                                                                                       "serviceName": "cdp-portal-frontend",
                                                                                       "environments":
                                                                                           [
                                                                                              "ext-test",
                                                                                              "test"
                                                                                           ]
                                                                               }
                                                                               """)!;

        await autoDeploymentTriggerService.PersistTrigger(updatedTrigger, TestContext.Current.CancellationToken);
        triggerFromDb =
            await autoDeploymentTriggerService.FindForService("cdp-portal-frontend",
                TestContext.Current.CancellationToken);

        Assert.NotNull(triggerFromDb);
        Assert.Equal("cdp-portal-frontend", triggerFromDb.ServiceName);
        Assert.Equal(2, triggerFromDb.Environments.Count);
        Assert.Equal(["ext-test", "test"], triggerFromDb.Environments);
    }

    [Fact]
    public async Task AutoDeploymentTriggerDeletesTriggerWithNoEnvironments()
    {
        var mongoFactory = CreateMongoDbClientFactory();
        IAutoDeploymentTriggerService autoDeploymentTriggerService =
            new AutoDeploymentTriggerService(mongoFactory, new LoggerFactory());

        var triggers = await autoDeploymentTriggerService.FindAll(TestContext.Current.CancellationToken);
        Assert.Empty(triggers);

        var trigger = JsonSerializer.Deserialize<AutoDeploymentTrigger>("""
                                                                        {
                                                                                "serviceName": "cdp-portal-backend",
                                                                                "environments":
                                                                                    [
                                                                                       "infra-dev",
                                                                                       "development"
                                                                                    ]
                                                                        }
                                                                        """)!;

        await autoDeploymentTriggerService.PersistTrigger(trigger, TestContext.Current.CancellationToken);
        var triggerFromDb =
            await autoDeploymentTriggerService.FindForService("cdp-portal-backend",
                TestContext.Current.CancellationToken);

        Assert.NotNull(triggerFromDb);
        Assert.Equal("cdp-portal-backend", triggerFromDb.ServiceName);
        Assert.Equal(2, triggerFromDb.Environments.Count);
        Assert.Equal(["infra-dev", "development"], triggerFromDb.Environments);

        var updatedTrigger = JsonSerializer.Deserialize<AutoDeploymentTrigger>("""
                                                                               {
                                                                                       "serviceName": "cdp-portal-backend",
                                                                                       "environments": [ ]
                                                                               }
                                                                               """)!;

        await autoDeploymentTriggerService.PersistTrigger(updatedTrigger, TestContext.Current.CancellationToken);
        triggerFromDb =
            await autoDeploymentTriggerService.FindForService("cdp-portal-backend",
                TestContext.Current.CancellationToken);

        Assert.Null(triggerFromDb);
    }

    [Fact]
    public async Task AutoDeploymentTriggerDoesntPersistProdEnvironment()
    {
        var mongoFactory = CreateMongoDbClientFactory();
        IAutoDeploymentTriggerService autoDeploymentTriggerService =
            new AutoDeploymentTriggerService(mongoFactory, new LoggerFactory());

        var triggers = await autoDeploymentTriggerService.FindAll(TestContext.Current.CancellationToken);
        Assert.Empty(triggers);

        var trigger = JsonSerializer.Deserialize<AutoDeploymentTrigger>("""
                                                                        {
                                                                                "serviceName": "cdp-portal-backend",
                                                                                "environments":
                                                                                    [
                                                                                       "prod",
                                                                                       "development"
                                                                                    ]
                                                                        }
                                                                        """)!;

        await autoDeploymentTriggerService.PersistTrigger(trigger, TestContext.Current.CancellationToken);
        var triggerFromDb =
            await autoDeploymentTriggerService.FindForService("cdp-portal-backend",
                TestContext.Current.CancellationToken);

        Assert.NotNull(triggerFromDb);
        Assert.Equal("cdp-portal-backend", triggerFromDb.ServiceName);
        Assert.Single(triggerFromDb.Environments);
        Assert.Equal(["development"], triggerFromDb.Environments);
    }
}