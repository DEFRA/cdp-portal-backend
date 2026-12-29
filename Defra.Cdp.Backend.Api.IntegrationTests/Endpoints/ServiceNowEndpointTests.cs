using System.Net.Http.Json;
using Defra.Cdp.Backend.Api.Endpoints;
using Defra.Cdp.Backend.Api.Services.FeatureToggles;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Integrations.Models;
using Defra.Cdp.Backend.Api.Services.Snow;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Endpoints;

public class ServiceNowEndpointTests : IDisposable
{
    private readonly IFeatureTogglesService _featureToggles = Substitute.For<IFeatureTogglesService>();
    private readonly IIntegrationOutcomesService _outcomes = Substitute.For<IIntegrationOutcomesService>();
    private readonly IHost _host;

    public ServiceNowEndpointTests()
    {
        _host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddSingleton(_featureToggles);
                    services.AddSingleton(_outcomes);
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapServiceNowEndpoint());
                });
            })
            .Start();
    }

    public void Dispose() => _host.Dispose();

    private void TogglesOn(params string[] ids) =>
        _featureToggles.GetAllToggles(Arg.Any<CancellationToken>()).Returns(ids
            .Select(id => new FeatureToggle { Id = id, Url = "not-used", Active = true })
            .ToList());

    private void ServiceNowIsDown()
    {
        var now = DateTime.UtcNow;
        _outcomes.FailuresSinceLastSuccess(ServiceNowStatus.Integration, "prod", Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(new List<IntegrationOutcome>
            {
                Failure("service-1", now.AddMinutes(-30)),
                Failure("service-1", now.AddMinutes(-20)),
                Failure("service-2", now.AddMinutes(-10))
            });
    }

    private static IntegrationOutcome Failure(string service, DateTime at) => new()
    {
        Integration = ServiceNowStatus.Integration,
        Outcome = IntegrationOutcomeKinds.Failure,
        Subject = service,
        Environment = "prod",
        At = at
    };

    private async Task<bool> NoticeShown()
    {
        var notice = await _host.GetTestClient().GetFromJsonAsync<ServiceNowNotice>(
            "/servicenow/notice?environment=prod", TestContext.Current.CancellationToken);
        return notice!.Show;
    }

    [Fact]
    public async Task ShownWhileTheManualToggleIsOn()
    {
        TogglesOn(ServiceNowStatus.ManualToggleId);

        Assert.True(await NoticeShown());
        await _outcomes.DidNotReceiveWithAnyArgs()
            .FailuresSinceLastSuccess(default!, default!, default, default);
    }

    [Fact]
    public async Task HiddenWhenAutomaticDetectionIsOff()
    {
        TogglesOn();
        ServiceNowIsDown();

        Assert.False(await NoticeShown());
    }

    [Fact]
    public async Task ShownWhenAutomaticDetectionSeesServiceNowDown()
    {
        TogglesOn(ServiceNowStatus.AutoDetectionToggleId);
        ServiceNowIsDown();

        Assert.True(await NoticeShown());
    }

    [Fact]
    public async Task HiddenWhenAutomaticDetectionSeesServiceNowUp()
    {
        TogglesOn(ServiceNowStatus.AutoDetectionToggleId);
        _outcomes.FailuresSinceLastSuccess(ServiceNowStatus.Integration, "prod", Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(new List<IntegrationOutcome>());

        Assert.False(await NoticeShown());
    }
}
