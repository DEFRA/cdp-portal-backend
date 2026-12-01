using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.IntegrationTests.Utils;
using Defra.Cdp.Backend.Api.Services.FeatureToggles;
using Microsoft.Extensions.Logging.Abstractions;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.FeatureToggles;

public class FeatureTogglesServiceTest(MongoContainerFixture fixture) : ServiceTest(fixture)
{
    [Fact]
    public async Task ActiveToggleDisablesPagesUnderItsUrl()
    {
        var service = new FeatureTogglesService(CreateMongoDbClientFactory(), new NullLoggerFactory());
        await service.CreateToggle(
            new FeatureToggle { Id = "disable-page-test", Name = "Disable page", Url = "/page-test", Active = true },
            TestContext.Current.CancellationToken);

        Assert.True(await service.IsAnyToggleActiveForPath("/page-test/start", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ActiveToggleWithoutUrlDisablesNoPages()
    {
        var service = new FeatureTogglesService(CreateMongoDbClientFactory(), new NullLoggerFactory());
        await service.CreateToggle(
            new FeatureToggle { Id = "flag-test", Name = "Plain flag", Url = "", Active = true },
            TestContext.Current.CancellationToken);

        Assert.False(await service.IsAnyToggleActiveForPath("/flag-test-page", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ActiveToggleWithNullUrlDisablesNoPages()
    {
        var service = new FeatureTogglesService(CreateMongoDbClientFactory(), new NullLoggerFactory());
        await service.CreateToggle(
            new FeatureToggle { Id = "null-flag-test", Name = "Null flag", Url = null!, Active = true },
            TestContext.Current.CancellationToken);

        Assert.False(await service.IsAnyToggleActiveForPath("/null-flag-test-page", TestContext.Current.CancellationToken));
    }
}
