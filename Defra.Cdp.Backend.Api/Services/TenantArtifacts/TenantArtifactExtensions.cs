using Defra.Cdp.Backend.Api.Config;

namespace Defra.Cdp.Backend.Api.Services.TenantArtifacts;

public static class TenantArtifactExtensions
{
    public static void AddTenantArtifacts(this IServiceCollection service, IConfiguration configuration)
    {
        service.Configure<EcrEventListenerOptions>(configuration.GetSection(EcrEventListenerOptions.Prefix));

        service.AddSingleton<IDeployableArtifactsService, DeployableArtifactsService>();
        service.AddSingleton<IEcrEventsService, EcrEventsService>();
        service.AddSingleton<EcrEventHandler>();
        
        // Start event listener
        service.AddHostedService<EcrEventListener>();
    }
}