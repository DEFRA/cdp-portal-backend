namespace Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;

public static class AutoDeploymentTriggerExtensions
{
    public static void AddAutoDeploymentTriggers(this IServiceCollection service)
    {
        service.AddSingleton<IAutoDeploymentTriggerService, AutoDeploymentTriggerService>();
        service.AddSingleton<IAutoDeploymentTriggerExecutor, AutoDeploymentTriggerExecutor>();
    }
}
