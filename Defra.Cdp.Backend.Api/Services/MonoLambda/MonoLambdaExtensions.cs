using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.MonoLambda.Handlers;

namespace Defra.Cdp.Backend.Api.Services.MonoLambda;

public static class MonoLambdaExtensions
{
    public static void AddMonoLambda(this IServiceCollection service, IConfiguration configuration)
    {
        service.Configure<MonoLambdaOptions>(configuration.GetSection(MonoLambdaOptions.Prefix));
        service.AddSingleton<IMonoLambdaTrigger, MonoLambdaTrigger>();
        service.AddSingleton<IMonoLambdaEventHandler, PlatformStateHandler>();
        service.AddSingleton<IMonoLambdaEventHandler, GrafanaSnapshotHandler>();
        service.AddSingleton<IMonoLambdaEventHandler, SecretUpdatesHandler>();
        
        // Start event listener
        service.AddHostedService<MonoLambdaEventListener>();
    }
}