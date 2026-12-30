using Defra.Cdp.Backend.Api.Services.Notifications.Slack;

namespace Defra.Cdp.Backend.Api.Services.Notifications;

public static class NotificationExtensions
{
    public static void AddNotifications(this IServiceCollection service)
    {
        service.AddSingleton<INotificationDispatcher, NotificationDispatcher>();
        service.AddSingleton<INotificationRuleService, NotificationRuleService>();
        service.AddSingleton<ISlackClient, SlackLambdaClient>();

    }
}
