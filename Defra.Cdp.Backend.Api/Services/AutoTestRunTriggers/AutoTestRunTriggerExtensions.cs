namespace Defra.Cdp.Backend.Api.Services.AutoTestRunTriggers;

public static class AutoTestRunTriggerExtensions
{
    public static void AddAutoTestRunTriggers(this IServiceCollection service)
    {
        service.AddSingleton<IAutoTestRunTriggerService, AutoTestRunTriggerService>();
        service.AddSingleton<AutoTestRunTriggerEventHandler>();
    }
}
