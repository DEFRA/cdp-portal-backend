namespace Defra.Cdp.Backend.Api.Services.Sboms;

public static class SbomExtensions
{
    public static void AddSbom(this IServiceCollection service, bool devMode)
    {
        if (devMode)
        {
            service.AddSingleton<ISbomExplorerClient, NoOpSbomExplorerClient>();
        }
        else
        {
            service.AddSingleton<ISbomExplorerClient, SbomExplorerClient>();
        }

        service.AddSingleton<ISbomEcrEventHandler, SbomEcrEventHandler>();
        service.AddSingleton<ISbomDeploymentEventHandler, SbomDeploymentEventHandler>();
        service.AddSingleton<ISbomServiceOwnershipHandler, SbomServiceOwnershipHandler>();
    }
}