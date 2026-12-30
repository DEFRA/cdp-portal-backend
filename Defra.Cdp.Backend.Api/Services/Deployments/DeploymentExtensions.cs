using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.CodeBuild;
using Defra.Cdp.Backend.Api.Services.Deployments.Ecs;

namespace Defra.Cdp.Backend.Api.Services.Deployments;

public static class DeploymentExtensions
{
    public static void AddDeployments(this IServiceCollection service, IConfiguration configuration)
    {
        service.Configure<EcsEventListenerOptions>(configuration.GetSection(EcsEventListenerOptions.Prefix));
        
        service.AddSingleton<IEcsEventsService, EcsEventsService>();
        service.AddSingleton<IDeploymentsService, DeploymentsService>();
        service.AddSingleton<IServiceDeploymentExecutor, ServiceDeploymentExecutor>();
        service.AddSingleton<TaskStateChangeEventHandler>();
        service.AddSingleton<DeploymentStateChangeEventHandler>();
        service.AddSingleton<LambdaMessageHandler>();
        service.AddSingleton<CodeBuildStateChangeHandler>();
        
        service.AddHostedService<EcsEventListener>();
    }
}