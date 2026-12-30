using Defra.Cdp.Backend.Api.Config;

namespace Defra.Cdp.Backend.Api.Services.Secrets;

public static class SecretsExtensions
{
    public static void AddTenantSecrets(this IServiceCollection service, IConfiguration configuration)
    {
       service.Configure<SecretEventListenerOptions>(configuration.GetSection(SecretEventListenerOptions.Prefix));

       service.AddSingleton<ISecretsService, SecretsService>();
       service.AddSingleton<IManageSecretsClient, ManageSecretsClient>();
       service.AddSingleton<ISecretEventHandler, SecretEventHandler>();
       
       service.AddHostedService<SecretEventListener>();
    }
}