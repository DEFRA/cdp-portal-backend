using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;

namespace Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents;

public static class GithubWorkflowEventsExtensions
{
    public static void AddGithubWorkflowEvents(this IServiceCollection service, IConfiguration configuration)
    {
        service.Configure<GithubWorkflowEventListenerOptions>(
            configuration.GetSection(GithubWorkflowEventListenerOptions.Prefix));

        service.AddSingleton<IGithubWorkflowEventHandler, AppConfigsService>();
        service.AddSingleton<IGithubWorkflowEventHandler, AppConfigVersionsService>();
        service.AddSingleton<IGithubWorkflowEventHandler, TeamsEventHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, UsersEventHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrEventHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrClosedHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrMergedHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestFailedHandler>();
        service.AddSingleton<IGithubWorkflowEventHandler, ServiceNowChangeRequestHandler>();
        
        // Start event listener
        service.AddHostedService<GithubWorkflowEventListener>();
    }

    public static void AddAppConfigService(this IServiceCollection service)
    {
        service.AddSingleton<IAppConfigsService, AppConfigsService>();
        service.AddSingleton<IAppConfigVersionsService, AppConfigVersionsService>();
    }
}