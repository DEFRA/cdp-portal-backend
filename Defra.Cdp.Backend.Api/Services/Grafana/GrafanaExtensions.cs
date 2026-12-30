namespace Defra.Cdp.Backend.Api.Services.Grafana;

public static class GrafanaExtensions
{
    public static void AddGrafanaAlertPromotion(this IServiceCollection service)
    {
        service.AddSingleton<IGrafanaPlaygroundService, GrafanaPlaygroundService>();
        service.AddSingleton<IGrafanaPlaygroundsClient, GrafanaPlaygroundsClient>();
        service.AddSingleton<IGrafanaGithubWorkflowService, GrafanaGithubWorkflowService>();
        service.AddSingleton<IGrafanaPromotionRequestService, GrafanaPromotionRequestService>();
    }
}